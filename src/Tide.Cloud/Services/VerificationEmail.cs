using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Services;

public static class VerificationEmail
{
    public static async Task SendAsync(PageModel page, UserManager<IdentityUser> users, IEmailSender sender, IdentityUser user)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var url = page.Url.Page("/VerifyEmail", null, new { userId = user.Id, token }, page.Request.Scheme)!;
        await sender.SendEmailAsync(user.Email!, "Verifiko llogarinë tënde Tide", $"<p>Për të aktivizuar llogarinë, hap këtë lidhje:</p><p><a href=\"{HtmlEncoder.Default.Encode(url)}\">Verifiko emailin</a></p><p>Nëse nuk e kërkove këtë llogari, mund ta injorosh këtë mesazh.</p>");
    }
}
