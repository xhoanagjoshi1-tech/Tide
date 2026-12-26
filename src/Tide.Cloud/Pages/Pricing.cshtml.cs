using Microsoft.AspNetCore.Mvc.RazorPages;
using Tide.Cloud.Models;

namespace Tide.Cloud.Pages;

public class PricingModel(PlanCatalog plans, IConfiguration configuration) : PageModel
{
    public IReadOnlyList<PlanInfo> Plans => plans.All;
    public string PaddleClientToken => configuration["Paddle:ClientToken"] ?? "";
    public string PaddleEnvironment => configuration["Paddle:Environment"] ?? "sandbox";
    public bool SignedIn => User.Identity?.IsAuthenticated == true;
    public void OnGet() { }
}
