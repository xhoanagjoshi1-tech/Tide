using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace Tide.Cloud.Services;

// Remembers, in the browser that registered, which account waits for its email. Once the link is opened,
// on any device, that browser continues by itself. Only this browser can do so, since the cookie stays in it.
public sealed class PendingSignUp(IDataProtectionProvider protection)
{
    const string Cookie = "tide-signup";
    static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);
    readonly ITimeLimitedDataProtector protector = protection.CreateProtector("Tide.PendingSignUp").ToTimeLimitedDataProtector();

    public void Remember(HttpContext http, IdentityUser user, string? returnUrl) => http.Response.Cookies.Append(Cookie,
        protector.Protect(JsonSerializer.Serialize(new Pending(user.Id, user.Email!, user.SecurityStamp!, returnUrl)), Lifetime),
        new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, MaxAge = Lifetime });

    public Pending? Read(HttpContext http)
    {
        if (http.Request.Cookies[Cookie] is not { } value) return null;
        try { return JsonSerializer.Deserialize<Pending>(protector.Unprotect(value)); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    public void Forget(HttpContext http) => http.Response.Cookies.Delete(Cookie);

    public sealed record Pending(string UserId, string Email, string Stamp, string? ReturnUrl);
}
