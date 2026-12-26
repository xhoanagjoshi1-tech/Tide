using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Pages;

public class ResetPasswordModel(UserManager<IdentityUser> users) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    public void OnGet(string? email, string? token) { Input.Email = email ?? ""; Input.Token = token ?? ""; }
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = await users.FindByEmailAsync(Input.Email);
        if (user is null) return RedirectToPage("/ResetPasswordConfirmation");
        var result = await users.ResetPasswordAsync(user, Input.Token, Input.Password);
        if (result.Succeeded) return RedirectToPage("/ResetPasswordConfirmation");
        foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Code == "InvalidToken" ? "Lidhja ka skaduar. Kërko një lidhje të re." : "Fjalëkalimi nuk i plotëson kërkesat.");
        return Page();
    }
    public sealed class InputModel
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required] public string Token { get; set; } = "";
        [Required, StringLength(128, MinimumLength = 12), DataType(DataType.Password)] public string Password { get; set; } = "";
        [Required, DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Fjalëkalimet nuk përputhen.")] public string ConfirmPassword { get; set; } = "";
    }
}
