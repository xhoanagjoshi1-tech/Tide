using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tide.Cloud.Services;

namespace Tide.Cloud.Pages;

// POST leaves for Google; GET is where Google's answer lands.
public class ExternalLoginModel(SignInManager<IdentityUser> signInManager, UserManager<IdentityUser> users) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [TempData] public string? Notice { get; set; }

    public async Task<IActionResult> OnPostAsync()
    {
        const string google = GoogleDefaults.AuthenticationScheme;
        if (!(await signInManager.GetExternalAuthenticationSchemesAsync()).Any(x => x.Name == google)) return NotFound();
        var properties = signInManager.ConfigureExternalAuthenticationProperties(google, Url.Page("/ExternalLogin", new { ReturnUrl }));
        // Lets people with several Google accounts choose every time.
        properties.SetParameter("prompt", "select_account");
        return Challenge(properties, google);
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await signInManager.GetExternalLoginInfoAsync() is not { } info) return Back("Hyrja me Google nuk u krye. Provo sërish.");
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        var result = await signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false);
        if (result.Succeeded) return Next();
        if (result.IsNotAllowed || result.IsLockedOut) return Back("Kjo llogari nuk mund të hyjë tani. Na kontakto.");

        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(email) || !GoogleSignIn.HasVerifiedEmail(info)) return Back("Google nuk e ka verifikuar këtë adresë emaili.");
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
            if (!(await users.CreateAsync(user)).Succeeded) return Back("Llogaria nuk u krijua. Provo sërish.");
        }
        else if (!user.EmailConfirmed)
        {
            // Someone registered this address without ever proving it is theirs, so their password must not stay.
            user.EmailConfirmed = true;
            await users.RemovePasswordAsync(user);
        }
        else if (!GoogleSignIn.OwnsMailbox(info, email)) return Back("Kjo adresë ka tashmë një llogari me fjalëkalim. Hyr me fjalëkalimin.");

        if (!(await users.AddLoginAsync(user, info)).Succeeded) return Back("Llogaria nuk u lidh me Google. Provo sërish.");
        if (!await signInManager.CanSignInAsync(user)) return Back("Kjo llogari nuk mund të hyjë tani. Na kontakto.");
        await signInManager.SignInAsync(user, isPersistent: false, info.LoginProvider);
        return Next();
    }

    IActionResult Next() => Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Account");
    IActionResult Back(string notice)
    {
        Notice = notice;
        return RedirectToPage("/Login", new { ReturnUrl });
    }
}
