using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tide.Cloud.Services;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace Tide.Cloud.Pages;

public class RegisterModel(UserManager<IdentityUser> users, IEmailSender emailSender) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = new IdentityUser { UserName = Input.Email.Trim(), Email = Input.Email.Trim() };
        var created = await users.CreateAsync(user, Input.Password);
        if (!created.Succeeded)
        {
            foreach (var error in created.Errors) ModelState.AddModelError(string.Empty, error.Code switch { "DuplicateUserName" or "DuplicateEmail" => "Kjo adresë emaili ka tashmë një llogari.", "PasswordTooShort" => "Fjalëkalimi duhet të ketë të paktën 12 karaktere.", _ => "Llogaria nuk u krijua. Kontrollo të dhënat dhe provo sërish." });
            return Page();
        }
        await VerificationEmail.SendAsync(this, users, emailSender, user);
        return RedirectToPage("/RegisterConfirmation", new { email = user.Email });
    }

    public sealed class InputModel
    {
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        [Required, StringLength(128, MinimumLength = 12), DataType(DataType.Password)] public string Password { get; set; } = "";
        [Required, DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Fjalëkalimet nuk përputhen.")] public string ConfirmPassword { get; set; } = "";
    }
}
