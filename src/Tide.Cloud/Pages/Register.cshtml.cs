using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tide.Cloud.Data;
using Tide.Cloud.Services;

namespace Tide.Cloud.Pages;

public class RegisterModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signInManager, ApplicationDbContext db, IEmailSender emailSender, PendingSignUp pending) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public IActionResult OnGet() => !signInManager.IsSignedIn(User) ? Page()
        : Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Account");

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = new IdentityUser { UserName = Input.Email.Trim(), Email = Input.Email.Trim() };
        var created = await users.CreateAsync(user, Input.Password);
        if (!created.Succeeded)
        {
            foreach (var problem in created.Errors.Select(x => Explain(x.Code)).Distinct()) ModelState.AddModelError(string.Empty, problem);
            return Page();
        }
        await db.ProfileAsync(user.Id);
        await VerificationEmail.SendAsync(this, users, emailSender, user);
        pending.Remember(HttpContext, user, Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null);
        return RedirectToPage("/RegisterConfirmation");
    }

    static string Explain(string code) => code switch
    {
        "DuplicateUserName" or "DuplicateEmail" => "Kjo adresë emaili ka tashmë një llogari.",
        "PasswordTooShort" => "Fjalëkalimi duhet të ketë të paktën 12 karaktere.",
        _ when code.StartsWith("Password", StringComparison.Ordinal) => "Fjalëkalimi duhet të ketë shkronjë të madhe, shkronjë të vogël, numër dhe shenjë.",
        _ => "Llogaria nuk u krijua. Kontrollo të dhënat dhe provo sërish."
    };

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Shkruaj emailin."), EmailAddress(ErrorMessage = "Kjo nuk duket si adresë emaili."), StringLength(256)] public string Email { get; set; } = "";
        [Required(ErrorMessage = "Shkruaj një fjalëkalim."), StringLength(128, MinimumLength = 12, ErrorMessage = "Fjalëkalimi duhet të ketë të paktën 12 karaktere."), DataType(DataType.Password)] public string Password { get; set; } = "";
        [Required(ErrorMessage = "Përsërit fjalëkalimin."), DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Fjalëkalimet nuk përputhen.")] public string ConfirmPassword { get; set; } = "";
    }
}
