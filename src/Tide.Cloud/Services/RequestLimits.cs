using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Tide.Cloud.Services;

// How often one internet address may try. Without this anyone could guess passwords all day, or have
// the portal send emails to strangers.
public static class RequestLimits
{
    static readonly string[] Emails = ["Register", "ForgotPassword", "ResendVerification"];
    static readonly string[] Attempts = [.. Emails, "Login", "ResetPassword", "/api/connect"];

    public static void Add(WebApplicationBuilder builder)
    {
        var attempts = builder.Configuration.GetValue("Limits:AttemptsPerMinute", 10);
        var emails = builder.Configuration.GetValue("Limits:EmailsPerHour", 20);
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                Limit(http => Route(http) != "Error", 600, TimeSpan.FromMinutes(1)),
                Limit(http => Sends(http, Attempts), attempts, TimeSpan.FromMinutes(1)),
                Limit(http => Sends(http, Emails), emails, TimeSpan.FromHours(1)));
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();
                return ValueTask.CompletedTask;
            };
        });
    }

    static PartitionedRateLimiter<HttpContext> Limit(Func<HttpContext, bool> counts, int most, TimeSpan window) =>
        PartitionedRateLimiter.Create<HttpContext, string>(http => counts(http)
            ? RateLimitPartition.GetFixedWindowLimiter(Visitor(http.Connection.RemoteIpAddress), _ => new() { PermitLimit = most, Window = window })
            : RateLimitPartition.GetNoLimiter(""));

    // The route and not the address as typed, because /login/ opens the same page.
    static string? Route(HttpContext http) => (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
    static bool Sends(HttpContext http, string[] routes) => HttpMethods.IsPost(http.Request.Method) && routes.Contains(Route(http), StringComparer.OrdinalIgnoreCase);

    // A home or a phone gets a whole /64 of IPv6 addresses, so those count as one visitor.
    public static string Visitor(IPAddress? address)
    {
        if (address is null) return "?";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes(), 0, 8) : address.ToString();
    }
}
