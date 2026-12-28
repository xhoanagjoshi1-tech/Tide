namespace Tide.Cloud.Models;

public class UserProfile
{
    public string UserId { get; set; } = "";
    public string PlanKey { get; set; } = "free";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastSignInAtUtc { get; set; }
    public bool Suspended { get; set; }
}

public class TideSubscription
{
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public string PlanKey { get; set; } = "";
    public string BillingInterval { get; set; } = "month";
    public string Status { get; set; } = "pending";
    public string ProviderCustomerId { get; set; } = "";
    public string ProviderSubscriptionId { get; set; } = "";
    public DateTime? CurrentPeriodEndsAtUtc { get; set; }
    // occurred_at of the newest applied event. Paddle does not guarantee delivery order.
    public DateTime? LastEventAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class BillingWebhookEvent
{
    public long Id { get; set; }
    public string ProviderEventId { get; set; } = "";
    public string EventType { get; set; } = "";
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Processed { get; set; }
}

public class CheckoutAttempt
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = "";
    public string PlanKey { get; set; } = "";
    public string BillingInterval { get; set; } = "month";
    public string PriceId { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddHours(24);
    public bool Consumed { get; set; }
}

public class TideDevice
{
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Platform { get; set; } = "";
    public string AppVersion { get; set; } = "";
    // SHA-256 of the key Tide keeps on that computer. The key itself is never stored here.
    public string TokenHash { get; set; } = "";
    public DateTime RegisteredAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;
    public bool Revoked { get; set; }
}

// How much Tide was used on one computer in one day. Only counts: never texts, titles, pages or programs.
public class UsageDay
{
    public string UserId { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public DateOnly Day { get; set; }
    public int Minutes { get; set; }
    public int Searches { get; set; }
}

public class TideOrganization
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string OwnerUserId { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class OrganizationMembership
{
    public long Id { get; set; }
    public long OrganizationId { get; set; }
    public string UserId { get; set; } = "";
    public string Role { get; set; } = "member";
    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;
}
