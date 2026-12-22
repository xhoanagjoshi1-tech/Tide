using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Pages;

public class VerifyEmailModel(UserManager<IdentityUser> users) : PageModel
{
    public bool Success { get; private set; }
    public string Message { get; private set; } = "Lidhja e verifikimit nuk është e vlefshme.";

    public async Task OnGetAsync(string? userId, string? token)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token)) return;
        var user = await users.FindByIdAsync(userId);
        if (user is null) return;
        var result = await users.ConfirmEmailAsync(user, token);
        Success = result.Succeeded;
        Message = Success ? "Emaili u verifikua. Tani mund të hysh në llogari." : "Lidhja ka skaduar ose është përdorur. Regjistrohu sërish ose kërko një lidhje të re.";
    }
}
