using Microsoft.AspNetCore.HttpOverrides;

namespace Tide.Cloud.Services;

// Portal:Address is how people reach the portal when a tunnel or another server on this computer answers
// for it with https. Links in emails and the return from Google then always carry this address.
public static class PublicAddress
{
    public static Uri? Read(IConfiguration configuration)
    {
        var text = configuration["Portal:Address"];
        if (string.IsNullOrWhiteSpace(text)) return null;
        return Uri.TryCreate(text.Trim(), UriKind.Absolute, out var address) && address is { Scheme: "https", PathAndQuery: "/", Fragment: "", UserInfo: "" }
            ? address : throw new InvalidOperationException("Portal:Address duhet të jetë si https://tide.example, pa asgjë pas emrit.");
    }

    public static void Use(WebApplication app)
    {
        if (Read(app.Configuration) is not { } address) return;
        // Believed only when they come from this computer, which is the default. The last visitor address
        // is the one the tunnel itself added; anything before it may be made up.
        app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto });
        app.Use((http, next) =>
        {
            var request = http.Request;
            if (request.IsHttps && string.Equals(request.Host.Value, address.Authority, StringComparison.OrdinalIgnoreCase) || request.Path == "/health") return next(http);
            if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                http.Response.Redirect(address.GetLeftPart(UriPartial.Authority) + request.PathBase.ToUriComponent() + request.Path.ToUriComponent() + request.QueryString.ToUriComponent());
            else http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        });
    }
}
