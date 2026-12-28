using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;
using Tide.Cloud.Models;

namespace Tide.Cloud.Pages;

[Authorize]
public class AccountModel(ApplicationDbContext db, UserManager<IdentityUser> users, PlanCatalog plans) : PageModel
{
    public string Email { get; private set; } = "";
    public PlanInfo Plan { get; private set; } = new("free", "Free", "", "", "", "", "", []);
    public TideSubscription? Subscription { get; private set; }
    public List<TideDevice> Devices { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var userId = users.GetUserId(User)!;
        Email = User.Identity?.Name ?? "";
        Plan = plans.Get((await db.ProfileAsync(userId)).PlanKey);
        Subscription = await db.Subscriptions.Where(x => x.UserId == userId).OrderByDescending(x => x.UpdatedAtUtc).FirstOrDefaultAsync();
        Devices = await db.Devices.Where(x => x.UserId == userId && !x.Revoked).OrderByDescending(x => x.LastSeenAtUtc).ToListAsync();
    }

    public async Task<IActionResult> OnPostDisconnectAsync(long id)
    {
        var userId = users.GetUserId(User);
        await db.Devices.Where(x => x.Id == id && x.UserId == userId).ExecuteUpdateAsync(x => x.SetProperty(d => d.Revoked, true).SetProperty(d => d.TokenHash, ""));
        return RedirectToPage();
    }

    public static string Describe(TideDevice device) => string.Join(" · ", new[]
    {
        device.Platform switch { "windows" => "Windows", "macos" => "Mac", _ => "" },
        device.AppVersion == "" ? "" : "Tide " + device.AppVersion,
        $"lidhur më {device.RegisteredAtUtc:dd.MM.yyyy}"
    }.Where(x => x != ""));
}
