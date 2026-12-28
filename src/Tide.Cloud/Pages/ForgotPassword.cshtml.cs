using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Caching.Memory;

namespace Tide.Cloud.Pages;

public class ForgotPasswordModel(UserManager<IdentityUser> users, IEmailSender emailSender, IMemoryCache cache) : PageModel
{
    static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    [BindProperty] public InputModel Input { get; set; } = new();
    public void OnGet() { }
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = await users.FindByEmailAsync(Input.Email.Trim());
        if (user is not null && !cache.TryGetValue("reset-email:" + user.Id, out _))
        {
            cache.Set("reset-email:" + user.Id, true, Cooldown);
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var url = Url.Page("/ResetPassword", null, new { email = user.Email, token }, Request.Scheme)!;
            await emailSender.SendEmailAsync(user.Email!, "Rivendos fjalëkalimin Tide", $"<p>Për të vendosur fjalëkalim të ri, hap këtë lidhje:</p><p><a href=\"{HtmlEncoder.Default.Encode(url)}\">Rivendos fjalëkalimin</a></p><p>Nëse nuk e kërkove këtë, injoroje këtë mesazh.</p>");
        }
        return RedirectToPage("/ForgotPasswordConfirmation");
    }
    public sealed class InputModel { [Required(ErrorMessage = "Shkruaj emailin."), EmailAddress(ErrorMessage = "Kjo nuk duket si adresë emaili.")] public string Email { get; set; } = ""; }
}
