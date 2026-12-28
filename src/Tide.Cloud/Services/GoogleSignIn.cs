using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Identity;

namespace Tide.Cloud.Services;

// "Continue with Google". The button appears only when the two values from Google Cloud are set.
public static class GoogleSignIn
{
    public static void Add(WebApplicationBuilder builder)
    {
        var id = builder.Configuration["Google:ClientId"];
        var secret = builder.Configuration["Google:ClientSecret"];
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret)) return;
        builder.Services.AddAuthentication().AddGoogle(options =>
        {
            options.ClientId = id;
            options.ClientSecret = secret;
            // Tide needs only the address, so it does not ask for the name and picture.
            options.Scope.Remove("profile");
            options.ClaimActions.MapJsonKey("email_verified", "email_verified");
            options.ClaimActions.MapJsonKey("hd", "hd");
            // Cancelling at Google, or a broken answer, returns to our page instead of an error page.
            options.Events.OnRemoteFailure = context =>
            {
                context.Response.Redirect(context.Properties?.RedirectUri ?? "/ExternalLogin");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });
    }

    public static bool HasVerifiedEmail(ExternalLoginInfo info) =>
        bool.TryParse(info.Principal.FindFirstValue("email_verified"), out var verified) && verified;

    // Google answers for the mailbox itself only for Gmail and Workspace addresses. Any other address was
    // checked once, when the Google account was made, and may belong to someone else by now.
    public static bool OwnsMailbox(ExternalLoginInfo info, string email) =>
        email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(info.Principal.FindFirstValue("hd"));
}
