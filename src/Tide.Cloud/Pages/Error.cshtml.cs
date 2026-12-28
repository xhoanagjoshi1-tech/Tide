using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Pages;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public class ErrorModel : PageModel
{
    // Only a real failure has something to look up in the log.
    public string? RequestId => Response.StatusCode >= 500 ? Activity.Current?.Id ?? HttpContext.TraceIdentifier : null;
    public bool ShowRequestId => RequestId is not null;

    public (string Title, string Text) Problem => Response.StatusCode switch
    {
        StatusCodes.Status404NotFound => ("Kjo faqe nuk gjendet", "Kontrollo adresën ose kthehu te kryefaqja."),
        StatusCodes.Status429TooManyRequests => ("Shumë përpjekje", "Prit pak dhe provo sërish."),
        _ => ("Diçka nuk shkoi", "Provo sërish pas pak.")
    };
}
