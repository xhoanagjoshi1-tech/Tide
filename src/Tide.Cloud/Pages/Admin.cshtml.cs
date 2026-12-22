using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;

namespace Tide.Cloud.Pages;

[Authorize(Roles = "Admin")]
public class AdminModel(ApplicationDbContext db) : PageModel
{
    public int TotalUsers { get; set; }
    public int VerifiedUsers { get; set; }
    public int ActiveSubscriptions { get; set; }
    public List<AdminUserRow> RecentUsers { get; set; } = [];
    public async Task OnGetAsync()
    {
        TotalUsers = await db.Users.CountAsync();
        VerifiedUsers = await db.Users.CountAsync(x => x.EmailConfirmed);
        ActiveSubscriptions = await db.Subscriptions.CountAsync(x => x.Status == "active" || x.Status == "trialing");
        var users = await db.Users.OrderByDescending(x => x.Id).Take(30).Select(x => new AdminUserRow(x.Id, x.Email ?? "", x.EmailConfirmed, "free", false)).ToListAsync();
        var ids = users.Select(x => x.Id).ToArray();
        var profiles = await db.UserProfiles.Where(x => ids.Contains(x.UserId)).ToDictionaryAsync(x => x.UserId);
        RecentUsers = users.Select(x => profiles.TryGetValue(x.Id, out var p) ? x with { Plan = p.PlanKey, Suspended = p.Suspended } : x).ToList();
    }
}

public sealed record AdminUserRow(string Id, string Email, bool EmailConfirmed, string Plan = "free", bool Suspended = false);
