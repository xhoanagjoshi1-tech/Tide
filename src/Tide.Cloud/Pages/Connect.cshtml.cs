using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Tide.Cloud.Services;

namespace Tide.Cloud.Pages;

// Tide opens this page to sign in. The answer goes only to Tide on the computer that shows the page.
[Authorize]
public class ConnectModel(ConnectCodes codes, UserManager<IdentityUser> users, SignInManager<IdentityUser> signInManager) : PageModel
{
    [BindProperty(SupportsGet = true), Range(1024, 65535)] public int Port { get; set; }
    [BindProperty(SupportsGet = true), Required, RegularExpression("[A-Za-z0-9_-]{43}")] public string State { get; set; } = "";
    [BindProperty(SupportsGet = true, Name = "challenge"), Required, RegularExpression("[A-Za-z0-9_-]{43}")] public string Proof { get; set; } = "";
    [BindProperty(SupportsGet = true), StringLength(80)] public string? Device { get; set; }

    public Dictionary<string, string?> Link => new() { ["port"] = Port.ToString(), ["state"] = State, ["challenge"] = Proof, ["device"] = Device };

    public void OnGet() { }

    public IActionResult OnPost()
    {
        if (!ModelState.IsValid) return Page();
        var code = codes.Issue(users.GetUserId(User)!, Proof);
        return Redirect(QueryHelpers.AddQueryString($"http://127.0.0.1:{Port}/auth/return/tide", new Dictionary<string, string?> { ["code"] = code, ["state"] = State }));
    }

    public async Task<IActionResult> OnPostSwitchAsync()
    {
        if (!ModelState.IsValid) return Page();
        await signInManager.SignOutAsync();
        return RedirectToPage("/Login", new { returnUrl = Url.Page("/Connect", Link) });
    }
}
