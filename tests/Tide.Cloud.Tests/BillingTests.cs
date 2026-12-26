using System.Net;
using Tide.Cloud.Models;

namespace Tide.Cloud.Tests;

public class BillingTests(CloudSite site) : IClassFixture<CloudSite>
{
    static readonly DateTime Start = DateTime.UtcNow;

    async Task<string> StartCheckout(string userId, string plan) => await site.WithDb(async db =>
    {
        var attempt = new CheckoutAttempt { UserId = userId, PlanKey = plan, PriceId = $"pri_{plan}_month" };
        db.CheckoutAttempts.Add(attempt);
        await db.SaveChangesAsync();
        return attempt.Id;
    });

    Task<HttpStatusCode> Send(string type, string status, string subscription, string attempt, int minute, string plan = "personal", string? eventId = null) =>
        site.Webhook(new
        {
            event_id = eventId ?? "evt_" + Guid.NewGuid().ToString("N"),
            event_type = "subscription." + type,
            occurred_at = Start.AddMinutes(minute).ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ"),
            data = new { id = subscription, status, customer_id = "ctm_1", items = new[] { new { price = new { id = $"pri_{plan}_month" } } }, custom_data = new { tideCheckoutAttempt = attempt }, current_billing_period = (object?)null }
        });

    Task<string?> Plan(string userId) => site.WithDb(async db => (await db.UserProfiles.FindAsync(userId))?.PlanKey);
    static string NewId() => "sub_" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Canceled_subscription_returns_the_account_to_free()
    {
        var user = await site.CreateUser(); var sub = NewId(); var attempt = await StartCheckout(user.Id, "personal");
        await Send("created", "active", sub, attempt, 0);
        Assert.Equal("personal", await Plan(user.Id));

        Assert.Equal(HttpStatusCode.OK, await Send("canceled", "canceled", sub, attempt, 5));
        Assert.Equal("free", await Plan(user.Id));
    }

    [Fact]
    public async Task Late_older_event_does_not_restore_a_canceled_plan()
    {
        var user = await site.CreateUser(); var sub = NewId(); var attempt = await StartCheckout(user.Id, "personal");
        await Send("created", "active", sub, attempt, 0);
        await Send("canceled", "canceled", sub, attempt, 5);
        await Send("updated", "active", sub, attempt, 3);
        Assert.Equal("free", await Plan(user.Id));
    }

    [Fact]
    public async Task Ending_one_subscription_keeps_the_plan_paid_through_another()
    {
        var user = await site.CreateUser(); var first = NewId(); var second = NewId();
        var firstAttempt = await StartCheckout(user.Id, "personal"); var secondAttempt = await StartCheckout(user.Id, "professional");
        await Send("created", "active", first, firstAttempt, 0);
        await Send("created", "active", second, secondAttempt, 1, "professional");
        await Send("canceled", "canceled", first, firstAttempt, 2);
        Assert.Equal("professional", await Plan(user.Id));
    }

    [Fact]
    public async Task Payment_finished_after_an_hour_is_still_linked()
    {
        var user = await site.CreateUser(); var attempt = await StartCheckout(user.Id, "personal");
        await Send("created", "active", NewId(), attempt, 60);
        Assert.Equal("personal", await Plan(user.Id));
    }

    [Fact]
    public async Task Forged_and_repeated_events_change_nothing()
    {
        var user = await site.CreateUser(); var sub = NewId(); var attempt = await StartCheckout(user.Id, "personal");
        Assert.Equal(HttpStatusCode.Unauthorized, await site.Webhook(new { event_id = "evt_x", event_type = "subscription.created" }, "gabim"));
        await Send("created", "active", sub, attempt, 0, eventId: "evt_same_" + sub);
        Assert.Equal(HttpStatusCode.OK, await Send("canceled", "canceled", sub, attempt, 1, eventId: "evt_same_" + sub));
        Assert.Equal("personal", await Plan(user.Id));
    }
}
