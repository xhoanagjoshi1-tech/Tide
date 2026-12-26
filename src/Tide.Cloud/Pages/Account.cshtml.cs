using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;
using Tide.Cloud.Models;

namespace Tide.Cloud.Pages;

[Authorize]
public class AccountModel(ApplicationDbContext db, UserManager<IdentityUser> users, PlanCatalog plans) : PageModel
{
    public string Email { get; set; } = "";
    public PlanInfo Plan { get; set; } = new("free", "Free", "", "", "", "", "", []);
    public TideSubscription? Subscription { get; set; }
    public List<TideDevice> Devices { get; set; } = [];

    public async Task OnGetAsync()
    {
        var userId = users.GetUserId(User)!;
        Email = User.Identity?.Name ?? "";
        var profile = await db.UserProfiles.FindAsync(userId);
        if (profile is null)
        {
            profile = new UserProfile { UserId = userId };
            db.UserProfiles.Add(profile);
            await db.SaveChangesAsync();
        }
        Plan = plans.Get(profile?.PlanKey ?? "free");
        Subscription = await db.Subscriptions.Where(x => x.UserId == userId).OrderByDescending(x => x.UpdatedAtUtc).FirstOrDefaultAsync();
        Devices = await db.Devices.Where(x => x.UserId == userId).OrderByDescending(x => x.LastSeenAtUtc).ToListAsync();
    }
}
