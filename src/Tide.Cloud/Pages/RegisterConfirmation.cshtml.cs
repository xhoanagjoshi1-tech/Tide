using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tide.Cloud.Pages;

public class RegisterConfirmationModel : PageModel
{
    public string Email { get; private set; } = "";
    public void OnGet(string? email) => Email = email ?? "adresën tënde";
}
