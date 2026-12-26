namespace Tide.Cloud.Models;

public sealed class PlanCatalog(IConfiguration configuration)
{
    readonly IConfiguration config = configuration;
    public static readonly string[] Keys = ["free", "personal", "professional", "business"];

    public IReadOnlyList<PlanInfo> All => Keys.Select(Get).ToArray();
    public PlanInfo Get(string key)
    {
        key = Keys.Contains(key, StringComparer.OrdinalIgnoreCase) ? key.ToLowerInvariant() : "free";
        var section = config.GetSection($"Plans:{key}");
        return new PlanInfo(key, section["Name"] ?? key, section["Description"] ?? "", section["MonthlyPrice"] ?? "", section["YearlyPrice"] ?? "", section["MonthlyPriceId"] ?? "", section["YearlyPriceId"] ?? "", section.GetSection("Features").Get<string[]>() ?? []);
    }
}

public sealed record PlanInfo(string Key, string Name, string Description, string MonthlyPrice, string YearlyPrice, string MonthlyPriceId, string YearlyPriceId, string[] Features);
