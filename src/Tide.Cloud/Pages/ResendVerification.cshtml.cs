using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Tide.Cloud.Services;

namespace Tide.Cloud.Pages;

public class ResendVerificationModel(UserManager<IdentityUser> users, IEmailSender emailSender, IMemoryCache cache) : PageModel
{
    static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    [BindProperty] public InputModel Input { get; set; } = new();
    public bool Sent { get; private set; }

    public void OnGet() { }

    // The answer is the same for every address, so the page does not reveal who has an account.
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        Sent = true;
        var user = await users.FindByEmailAsync(Input.Email.Trim());
        if (user is null || await users.IsEmailConfirmedAsync(user)) return Page();
        var key = "verification-email:" + user.Id;
        if (cache.TryGetValue(key, out _)) return Page();
        cache.Set(key, true, Cooldown);
        await VerificationEmail.SendAsync(this, users, emailSender, user);
        return Page();
    }

    public sealed class InputModel { [Required(ErrorMessage = "Shkruaj emailin."), EmailAddress(ErrorMessage = "Kjo nuk duket si adresë emaili."), StringLength(256)] public string Email { get; set; } = ""; }
}
