using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tide.Cloud.Services;

namespace Tide.Cloud.Pages;

public class RegisterConfirmationModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signInManager, PendingSignUp pending) : PageModel
{
    public string? Email { get; private set; }

    public void OnGet() => Email = pending.Read(HttpContext)?.Email;

    public async Task<IActionResult> OnGetStatusAsync() => new JsonResult(new { confirmed = await ConfirmedAsync() is not null });

    public async Task<IActionResult> OnGetContinueAsync()
    {
        var user = await ConfirmedAsync();
        var returnUrl = pending.Read(HttpContext)?.ReturnUrl;
        if (user is null || !await signInManager.CanSignInAsync(user)) return RedirectToPage("/Login", new { returnUrl });
        pending.Forget(HttpContext);
        await signInManager.SignInAsync(user, isPersistent: false);
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToPage("/Account");
    }

    // A changed password or a takeover through Google changes the stamp, and then this browser must sign in again.
    async Task<IdentityUser?> ConfirmedAsync() =>
        pending.Read(HttpContext) is { } known && await users.FindByIdAsync(known.UserId) is { EmailConfirmed: true } user && user.SecurityStamp == known.Stamp ? user : null;
}
