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
        if (result.Succeeded)
        {
            // The link reached this mailbox, which proves the address as well as the verification link would.
            if (!user.EmailConfirmed) { user.EmailConfirmed = true; await users.UpdateAsync(user); }
            return RedirectToPage("/ResetPasswordConfirmation");
        }
        foreach (var problem in result.Errors.Select(x => x.Code == "InvalidToken" ? "Lidhja ka skaduar. Kërko një lidhje të re." : "Fjalëkalimi duhet të ketë shkronjë të madhe, shkronjë të vogël, numër dhe shenjë.").Distinct())
            ModelState.AddModelError(string.Empty, problem);
        return Page();
    }
    public sealed class InputModel
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required] public string Token { get; set; } = "";
        [Required(ErrorMessage = "Shkruaj një fjalëkalim."), StringLength(128, MinimumLength = 12, ErrorMessage = "Fjalëkalimi duhet të ketë të paktën 12 karaktere."), DataType(DataType.Password)] public string Password { get; set; } = "";
        [Required(ErrorMessage = "Përsërit fjalëkalimin."), DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Fjalëkalimet nuk përputhen.")] public string ConfirmPassword { get; set; } = "";
    }
}
