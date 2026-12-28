using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Models;

namespace Tide.Cloud.Data;

public class ApplicationDbContext : IdentityDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<TideSubscription> Subscriptions => Set<TideSubscription>();
    public DbSet<TideDevice> Devices => Set<TideDevice>();
    public DbSet<UsageDay> UsageDays => Set<UsageDay>();
    public DbSet<BillingWebhookEvent> BillingWebhookEvents => Set<BillingWebhookEvent>();
    public DbSet<CheckoutAttempt> CheckoutAttempts => Set<CheckoutAttempt>();
    public DbSet<TideOrganization> Organizations => Set<TideOrganization>();
    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();

    public async Task<UserProfile> ProfileAsync(string userId)
    {
        if (await UserProfiles.FindAsync(userId) is { } known) return known;
        var profile = new UserProfile { UserId = userId };
        UserProfiles.Add(profile);
        await SaveChangesAsync();
        return profile;
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<UserProfile>().HasKey(x => x.UserId);
        builder.Entity<TideSubscription>().HasIndex(x => x.ProviderSubscriptionId).IsUnique().HasFilter("\"ProviderSubscriptionId\" <> ''");
        builder.Entity<BillingWebhookEvent>().HasIndex(x => x.ProviderEventId).IsUnique();
        builder.Entity<TideDevice>().HasIndex(x => new { x.UserId, x.DeviceId }).IsUnique();
        builder.Entity<TideDevice>().HasIndex(x => x.TokenHash).IsUnique().HasFilter("\"TokenHash\" <> ''");
        builder.Entity<UsageDay>().HasKey(x => new { x.UserId, x.DeviceId, x.Day });
        builder.Entity<UsageDay>().HasIndex(x => x.Day);
        builder.Entity<OrganizationMembership>().HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
    }
}
