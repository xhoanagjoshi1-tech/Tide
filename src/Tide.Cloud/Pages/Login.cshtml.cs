using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Pages;

public class LoginModel(SignInManager<IdentityUser> signInManager) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    // What another page wants to say here, such as a Google sign-in that did not finish.
    [TempData] public string? Notice { get; set; }

    public IActionResult OnGet() => signInManager.IsSignedIn(User) ? Next() : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var result = await signInManager.PasswordSignInAsync(Input.Email.Trim(), Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded) return Next();
        if (result.IsLockedOut) ModelState.AddModelError(string.Empty, "Shumë përpjekje. Provo përsëri pas pak.");
        else if (result.IsNotAllowed) ModelState.AddModelError(string.Empty, "Kjo llogari nuk mund të hyjë ende. Nëse nuk e ke verifikuar emailin, kërko një lidhje të re më poshtë; përndryshe na kontakto.");
        else ModelState.AddModelError(string.Empty, "Emaili ose fjalëkalimi nuk është i saktë.");
        return Page();
    }

    IActionResult Next() => Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Account");

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Shkruaj emailin."), EmailAddress(ErrorMessage = "Kjo nuk duket si adresë emaili.")] public string Email { get; set; } = "";
        [Required(ErrorMessage = "Shkruaj fjalëkalimin."), DataType(DataType.Password)] public string Password { get; set; } = "";
        public bool RememberMe { get; set; }
    }
}
