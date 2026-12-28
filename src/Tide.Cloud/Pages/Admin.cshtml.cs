using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;
using Tide.Cloud.Models;

namespace Tide.Cloud.Pages;

// Who uses Tide and how much. The portal has only counts, so there is nothing else to show.
[Authorize(Policy = "Founder")]
public class AdminModel(ApplicationDbContext db, TimeProvider clock) : PageModel
{
    const int PageSize = 50;

    [BindProperty(SupportsGet = true)] public string? Range { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Sort { get; set; }
    [BindProperty(SupportsGet = true)] public int P { get; set; } = 1;

    public bool Weekly => Range == "jave";
    public string Span => Weekly ? "12 javët e fundit" : "30 ditët e fundit";
    public List<(string Label, string Value, string Note)> Tiles { get; } = [];
    public ColumnChart Active { get; private set; } = null!;
    public ColumnChart Registered { get; private set; } = null!;
    public List<UserRow> Users { get; private set; } = [];
    public int Found { get; private set; }
    public int Pages => Math.Max(1, (Found + PageSize - 1) / PageSize);

    // Days are the user's own dates; the counts themselves say when Tide was really used.
    IQueryable<UsageDay> Used => db.UsageDays.Where(x => x.Minutes > 0 || x.Searches > 0);

    public async Task OnGetAsync()
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        await FillTilesAsync(today);
        var periods = Periods(today);
        Active = new("Përdorues aktivë", "active", Weekly, await CountAsync(periods, ActiveAsync));
        Registered = new("Regjistrime të reja", "new", Weekly, await CountAsync(periods, RegisteredAsync));
        await FillUsersAsync(periods[0].First);
    }

    (DateOnly First, DateOnly Last)[] Periods(DateOnly today)
    {
        if (!Weekly) return Enumerable.Range(0, 30).Select(i => today.AddDays(i - 29)).Select(day => (day, day)).ToArray();
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return Enumerable.Range(0, 12).Select(i => monday.AddDays(7 * (i - 11))).Select(first => (first, first.AddDays(6))).ToArray();
    }

    static async Task<List<Column>> CountAsync((DateOnly First, DateOnly Last)[] periods, Func<DateOnly, DateOnly, Task<int>> count)
    {
        var columns = new List<Column>();
        foreach (var (first, last) in periods) columns.Add(new(first, last, await count(first, last)));
        return columns;
    }

    Task<int> ActiveAsync(DateOnly first, DateOnly last) => Used.Where(x => x.Day >= first && x.Day <= last).Select(x => x.UserId).Distinct().CountAsync();
    Task<int> RegisteredAsync(DateOnly first, DateOnly last)
    {
        DateTime from = first.ToDateTime(TimeOnly.MinValue), to = last.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return db.UserProfiles.CountAsync(x => x.CreatedAtUtc >= from && x.CreatedAtUtc < to);
    }

    async Task FillTilesAsync(DateOnly today)
    {
        DateOnly week = today.AddDays(-6), month = today.AddDays(-29);
        var fresh = await RegisteredAsync(week, today);
        var change = fresh - await RegisteredAsync(week.AddDays(-7), today.AddDays(-7));
        var minutes = await Used.Where(x => x.Day >= month).SumAsync(x => (long)x.Minutes);
        var searches = await Used.Where(x => x.Day >= month).SumAsync(x => (long)x.Searches);
        Tiles.Add(("Përdorues", $"{await db.Users.CountAsync():N0}", $"{await db.Users.CountAsync(x => x.EmailConfirmed):N0} të verifikuar"));
        Tiles.Add(("Të rinj në 7 ditë", $"{fresh:N0}", change == 0 ? "njësoj si java para" : $"{change:+#;−#} nga java para"));
        Tiles.Add(("Aktivë sot", $"{await ActiveAsync(today, today):N0}", ""));
        Tiles.Add(("Aktivë në 7 ditë", $"{await ActiveAsync(week, today):N0}", ""));
        Tiles.Add(("Aktivë në 30 ditë", $"{await ActiveAsync(month, today):N0}", ""));
        Tiles.Add(("Orë në 30 ditë", $"{minutes / 60:N0}", ""));
        Tiles.Add(("Kërkime në 30 ditë", $"{searches:N0}", ""));
    }

    async Task FillUsersAsync(DateOnly first)
    {
        var people = db.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(Q))
        {
            var wanted = Q.Trim().ToUpperInvariant();
            people = people.Where(x => x.NormalizedEmail!.Contains(wanted));
        }
        Found = await people.CountAsync();
        P = Math.Clamp(P, 1, Pages);
        var rows = people.Select(user => new UserRow
        {
            Email = user.Email ?? "",
            Verified = user.EmailConfirmed,
            Google = db.UserLogins.Any(x => x.UserId == user.Id),
            Suspended = db.UserProfiles.Any(x => x.UserId == user.Id && x.Suspended),
            Registered = db.UserProfiles.Where(x => x.UserId == user.Id).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefault(),
            SignedIn = db.UserProfiles.Where(x => x.UserId == user.Id).Select(x => x.LastSignInAtUtc).FirstOrDefault(),
            LastActive = Used.Where(x => x.UserId == user.Id).Max(x => (DateOnly?)x.Day),
            Days = Used.Where(x => x.UserId == user.Id && x.Day >= first).Select(x => x.Day).Distinct().Count(),
            Minutes = Used.Where(x => x.UserId == user.Id && x.Day >= first).Sum(x => x.Minutes),
            Searches = Used.Where(x => x.UserId == user.Id && x.Day >= first).Sum(x => x.Searches),
            Platform = db.Devices.Where(x => x.UserId == user.Id && !x.Revoked).OrderByDescending(x => x.LastSeenAtUtc).Select(x => x.Platform).FirstOrDefault(),
            Version = db.Devices.Where(x => x.UserId == user.Id && !x.Revoked).OrderByDescending(x => x.LastSeenAtUtc).Select(x => x.AppVersion).FirstOrDefault()
        });
        rows = Sort switch
        {
            "email" => rows.OrderBy(x => x.Email),
            "hyrja" => rows.OrderByDescending(x => x.SignedIn).ThenBy(x => x.Email),
            "aktiv" => rows.OrderByDescending(x => x.LastActive).ThenBy(x => x.Email),
            "dite" => rows.OrderByDescending(x => x.Days).ThenBy(x => x.Email),
            "ore" => rows.OrderByDescending(x => x.Minutes).ThenBy(x => x.Email),
            "kerkime" => rows.OrderByDescending(x => x.Searches).ThenBy(x => x.Email),
            _ => rows.OrderByDescending(x => x.Registered).ThenBy(x => x.Email)
        };
        Users = await rows.Skip((P - 1) * PageSize).Take(PageSize).ToListAsync();
    }

    public Dictionary<string, string?> Link(string? range = null, string? sort = null, int page = 1) => new()
    {
        ["range"] = range ?? Range, ["q"] = Q, ["sort"] = sort ?? Sort, ["p"] = page > 1 ? page.ToString() : null
    };
}

public sealed class UserRow
{
    public string Email { get; init; } = "";
    public bool Verified { get; init; }
    public bool Google { get; init; }
    public bool Suspended { get; init; }
    public DateTime? Registered { get; init; }
    public DateTime? SignedIn { get; init; }
    public DateOnly? LastActive { get; init; }
    public int Days { get; init; }
    public int Minutes { get; init; }
    public int Searches { get; init; }
    public string? Platform { get; init; }
    public string? Version { get; init; }
}

public sealed record Column(DateOnly First, DateOnly Last, int Count)
{
    public string Label => First == Last ? $"{First:dd.MM}" : $"{First:dd.MM} – {Last:dd.MM}";
}

public sealed record ColumnChart(string Title, string Color, bool Weekly, List<Column> Columns)
{
    public const int Width = 560, Height = 190, Left = 40, Right = 548, Top = 18, Bottom = 162;
    public int Step { get; } = NiceStep(Columns.Max(x => x.Count));
    public int Ceiling => Step * Math.Max(1, (Columns.Max(x => x.Count) + Step - 1) / Step);
    public double Band => (double)(Right - Left) / Columns.Count;
    public double Y(double value) => Bottom - (Bottom - Top) * value / Ceiling;

    // Whole, round steps, at most four of them.
    static int NiceStep(int most)
    {
        for (var unit = 1; ; unit *= 10)
            foreach (var step in new[] { unit, 2 * unit, 5 * unit })
                if (step * 4L >= most) return step;
    }
}
