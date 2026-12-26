using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;
using Tide.Cloud.Models;

namespace Tide.Cloud.Services;

public static class BillingEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/billing/checkout-attempt", CreateCheckoutAttempt).RequireAuthorization().AddEndpointFilter(ValidateCsrf);
        app.MapPost("/billing/portal", CreatePortalSession).RequireAuthorization().AddEndpointFilter(ValidateCsrf);
        app.MapPost("/webhooks/paddle", HandlePaddleWebhook);
    }

    static async ValueTask<object?> ValidateCsrf(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
            await antiforgery.ValidateRequestAsync(context.HttpContext);
            return await next(context);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest(new { error = "csrf_validation_failed" });
        }
    }

    static async Task<IResult> CreatePortalSession(ClaimsPrincipal principal, ApplicationDbContext db, IConfiguration config, IHttpClientFactory clients, CancellationToken cancellationToken)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var subscription = await db.Subscriptions.Where(x => x.UserId == userId && x.Status == "active").OrderByDescending(x => x.UpdatedAtUtc).FirstOrDefaultAsync(cancellationToken);
        if (subscription is null || string.IsNullOrWhiteSpace(subscription.ProviderCustomerId) || string.IsNullOrWhiteSpace(subscription.ProviderSubscriptionId))
            return Results.BadRequest(new { error = "no_active_subscription" });
        var apiKey = config["Paddle:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey)) return Results.Problem("Paddle API is not configured yet.", statusCode: 503);
        var environment = config["Paddle:Environment"] ?? "sandbox";
        var baseUrl = environment == "sandbox" ? "https://sandbox-api.paddle.com" : "https://api.paddle.com";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/customers/{Uri.EscapeDataString(subscription.ProviderCustomerId)}/portal-sessions");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = JsonContent.Create(new { subscription_ids = new[] { subscription.ProviderSubscriptionId } });
        using var response = await clients.CreateClient().SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) return Results.Problem("Paddle nuk krijoi portalin e faturimit.", statusCode: 502);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var url = json.RootElement.GetProperty("data").GetProperty("urls").GetProperty("general").GetProperty("overview").GetString();
        return string.IsNullOrWhiteSpace(url) ? Results.Problem("Paddle nuk ktheu lidhje faturimi.", statusCode: 502) : Results.Ok(new { url });
    }

    static async Task<IResult> CreateCheckoutAttempt(CheckoutRequest request, ClaimsPrincipal principal, ApplicationDbContext db, PlanCatalog plans, IConfiguration config, CancellationToken cancellationToken)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Results.Unauthorized();
        if (request.BillingInterval is not ("month" or "year")) return Results.BadRequest(new { error = "billing_interval_invalid" });
        var plan = plans.Get(request.PlanKey);
        if (plan.Key == "free") return Results.BadRequest(new { error = "free_plan_has_no_checkout" });
        var priceId = request.BillingInterval == "month" ? plan.MonthlyPriceId : plan.YearlyPriceId;
        var clientToken = config["Paddle:ClientToken"];
        if (string.IsNullOrWhiteSpace(priceId) || string.IsNullOrWhiteSpace(clientToken)) return Results.Problem("Paddle sandbox products are not configured yet.", statusCode: 503);
        var attempt = new CheckoutAttempt { UserId = userId, PlanKey = plan.Key, BillingInterval = request.BillingInterval, PriceId = priceId };
        db.CheckoutAttempts.Add(attempt);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new { attemptId = attempt.Id, priceId, clientToken, environment = config["Paddle:Environment"] ?? "sandbox" });
    }

    static async Task<IResult> HandlePaddleWebhook(HttpRequest request, ApplicationDbContext db, PlanCatalog plans, IConfiguration config, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var secret = config["Paddle:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(secret)) return Results.Problem("Paddle webhook is not configured.", statusCode: 503);
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var raw = await reader.ReadToEndAsync(cancellationToken);
        if (!VerifySignature(raw, request.Headers["Paddle-Signature"].ToString(), secret)) return Results.Unauthorized();
        using var json = JsonDocument.Parse(raw);
        var root = json.RootElement;
        var eventId = root.TryGetProperty("event_id", out var eventIdElement) ? eventIdElement.GetString() : null;
        var eventType = root.TryGetProperty("event_type", out var eventTypeElement) ? eventTypeElement.GetString() : null;
        if (string.IsNullOrWhiteSpace(eventId) || string.IsNullOrWhiteSpace(eventType)) return Results.BadRequest();
        if (await db.BillingWebhookEvents.AnyAsync(x => x.ProviderEventId == eventId, cancellationToken)) return Results.Ok();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var received = new BillingWebhookEvent { ProviderEventId = eventId, EventType = eventType };
        db.BillingWebhookEvents.Add(received);
        // Every subscription.* event carries the full subscription, including canceled, paused and past_due.
        if (eventType.StartsWith("subscription.", StringComparison.Ordinal) && root.TryGetProperty("data", out var data))
            await ApplySubscriptionEvent(data, Time(root, "occurred_at") ?? DateTime.UtcNow, db, plans, cancellationToken);
        received.Processed = true;
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        loggerFactory.CreateLogger("PaddleWebhook").LogInformation("Processed Paddle event {EventType} {EventId}", eventType, eventId);
        return Results.Ok();
    }

    static async Task ApplySubscriptionEvent(JsonElement data, DateTime occurredAt, ApplicationDbContext db, PlanCatalog plans, CancellationToken cancellationToken)
    {
        var subscriptionId = Text(data, "id");
        if (string.IsNullOrWhiteSpace(subscriptionId)) return;
        var subscription = await db.Subscriptions.SingleOrDefaultAsync(x => x.ProviderSubscriptionId == subscriptionId, cancellationToken);
        if (subscription?.LastEventAtUtc > occurredAt) return;
        var items = data.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToArray() : [];
        var priceId = items.Length > 0 && items[0].TryGetProperty("price", out var price) ? Text(price, "id") : "";
        var plan = plans.All.FirstOrDefault(p => p.MonthlyPriceId == priceId || p.YearlyPriceId == priceId);
        if (subscription is null)
        {
            var attemptId = data.TryGetProperty("custom_data", out var custom) ? Text(custom, "tideCheckoutAttempt") : null;
            if (string.IsNullOrWhiteSpace(attemptId)) return;
            var attempt = await db.CheckoutAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, cancellationToken);
            if (attempt is null || attempt.Consumed || attempt.ExpiresAtUtc < occurredAt || attempt.PriceId != priceId) return;
            subscription = new TideSubscription { UserId = attempt.UserId, PlanKey = attempt.PlanKey, BillingInterval = attempt.BillingInterval, ProviderSubscriptionId = subscriptionId };
            attempt.Consumed = true;
            db.Subscriptions.Add(subscription);
        }
        else if (plan is not null)
        {
            subscription.PlanKey = plan.Key;
            subscription.BillingInterval = plan.YearlyPriceId == priceId ? "year" : "month";
        }

        subscription.Status = Text(data, "status") ?? "unknown";
        subscription.ProviderCustomerId = Text(data, "customer_id") ?? subscription.ProviderCustomerId;
        subscription.UpdatedAtUtc = DateTime.UtcNow;
        subscription.LastEventAtUtc = occurredAt;
        if (data.TryGetProperty("current_billing_period", out var period) && Time(period, "ends_at") is { } end)
            subscription.CurrentPeriodEndsAtUtc = end;
        var profile = await db.UserProfiles.FindAsync([subscription.UserId], cancellationToken);
        if (profile is null) { profile = new UserProfile { UserId = subscription.UserId }; db.UserProfiles.Add(profile); }
        if (subscription.Status is "active" or "trialing") { profile.PlanKey = subscription.PlanKey; return; }
        // Ending one subscription must not remove a plan the customer still pays for through another.
        profile.PlanKey = await db.Subscriptions
            .Where(x => x.UserId == subscription.UserId && x.Id != subscription.Id && (x.Status == "active" || x.Status == "trialing"))
            .OrderByDescending(x => x.UpdatedAtUtc).Select(x => x.PlanKey).FirstOrDefaultAsync(cancellationToken) ?? "free";
    }

    static DateTime? Time(JsonElement element, string name) =>
        DateTime.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value) ? value : null;

    static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static bool VerifySignature(string body, string header, string secret)
    {
        var parts = header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Split('=', 2)).Where(x => x.Length == 2).ToArray();
        var timestamp = parts.FirstOrDefault(x => x[0] == "ts")?.ElementAtOrDefault(1);
        var signatures = parts.Where(x => x[0] == "h1").Select(x => x[1]);
        if (timestamp is null || !long.TryParse(timestamp, out var seconds)) return false;
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seconds) > 300) return false;
        var payload = Encoding.UTF8.GetBytes(timestamp + ":" + body);
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return signatures.Any(signature => { try { return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(signature), expected); } catch (FormatException) { return false; } });
    }
}

public sealed record CheckoutRequest(string PlanKey, string BillingInterval);
