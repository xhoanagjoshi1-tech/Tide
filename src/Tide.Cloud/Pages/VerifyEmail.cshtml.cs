using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Pages;

public class VerifyEmailModel(UserManager<IdentityUser> users) : PageModel
{
    public bool Success { get; private set; }

    public async Task OnGetAsync(string? userId, string? token)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token)) return;
        var user = await users.FindByIdAsync(userId);
        Success = user is not null && (await users.ConfirmEmailAsync(user, token)).Succeeded;
    }
}
