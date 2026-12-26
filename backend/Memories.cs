using System.Globalization;
using System.Text.RegularExpressions;

// One page, document or conversation during one day. Tide saves the text each time it changes,
// so a morning in one document can be hundreds of captures but is a single memory.
// Id is its newest capture.
record Memory(long Id, string App, string Title, string From, string To, int Captures);
record MemoryDay(string Day, long Seconds, List<Memory> Memories);
record Moment(long Id, string At);
record Neighbour(long Id, string App, string Title, string At);
record OpenMemory(long Id, string App, string Title, string At, string Url, string Body, List<Moment> Moments, Neighbour? Previous, Neighbour? Next);
record Finding(long Id, string App, string Title, string At, string Text, int Captures);
record AppTime(string App, long Seconds);
record DayTime(string Day, long Seconds);

static partial class WindowTitle
{
    [GeneratedRegex(@"^(?:\(\d+\+?\)|[●•*])\s*")]
    private static partial Regex Mark();

    [GeneratedRegex(@"\s[-–—]\s(?:Google Chrome|Chromium|Mozilla Firefox|Firefox|Brave|Opera|Vivaldi|Safari|Visual Studio Code|Microsoft Visual Studio|Slack|Outlook|Word|Excel|PowerPoint|Notepad)$")]
    private static partial Regex Program();

    [GeneratedRegex(@"(?: and \d+ more pages?)?(?:\s-\s(?:Personal|Work|Profile \d+))?\s-\sMicrosoft\u200B? Edge$")]
    private static partial Regex Edge();

    // "(3) Kutia hyrëse - Google Chrome" and "Kutia hyrëse - Google Chrome" are the same page to the person reading it.
    public static string Clean(string title)
    {
        var name = title.Trim();
        while (Mark().Match(name) is { Success: true } mark) name = name[mark.Length..];
        name = Program().Replace(Edge().Replace(name, ""), "").Trim();
        return name.Length > 0 ? name : title.Trim();
    }
}

partial class Store
{
    const string Matching = "SELECT rowid FROM snapshots_search WHERE snapshots_search MATCH $p1";

    sealed record Seen(long Id, string App, string Title, string At, string LastSeen);

    static string Phrase(string words) => '"' + words.Replace("\"", "\"\"") + '"';

    // Days that have memories, newest first, starting from the given day. A topic keeps only captures that mention it.
    public (List<MemoryDay> Days, bool Older) MemoryDays(DateTime newest, int count, string topic = "")
    {
        var mentioned = topic == "" ? "" : $" AND id IN ({Matching})";
        var days = new List<string>();
        using (var r = Run($"SELECT DISTINCT substr(captured_at,1,10) AS day FROM snapshots WHERE captured_at < $p0{mentioned} ORDER BY day DESC LIMIT $p2",
            Day(newest.AddDays(1)), Phrase(topic), count + 1).ExecuteReader())
            while (r.Read()) days.Add(r.GetString(0));
        return (days.Take(count).Select(day => new MemoryDay(day, SecondsOn(day), Group(CapturesOn(day, topic)))).ToList(), days.Count > count);
    }

    long SecondsOn(string day) => (long)Run("SELECT COALESCE(SUM(seconds),0) FROM activity WHERE started_at >= $p0 AND started_at < $p1", day, NextDay(day)).ExecuteScalar()!;

    static string NextDay(string day) => Day(DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(1));

    List<Seen> CapturesOn(string day, string topic = "")
    {
        var mentioned = topic == "" ? "" : $" AND id IN ({Matching})";
        using var r = Run($"SELECT id,app,title,captured_at,last_seen_at FROM snapshots WHERE captured_at >= $p0 AND captured_at < $p2{mentioned} ORDER BY captured_at,id",
            day, Phrase(topic), NextDay(day)).ExecuteReader();
        var rows = new List<Seen>();
        while (r.Read()) rows.Add(new Seen(r.GetInt64(0), r.GetString(1), WindowTitle.Clean(r.GetString(2)), r.GetString(3), r.GetString(4)));
        return rows;
    }

    static IEnumerable<List<Seen>> Together(List<Seen> captures) =>
        captures.GroupBy(x => (x.App, Title: x.Title.ToUpperInvariant())).Select(x => x.ToList());

    static Memory Summary(List<Seen> captures)
    {
        var day = captures[0].At[..10];
        // The same text can be on screen again on another day. That does not make this day longer.
        var until = captures.Select(x => x.LastSeen.StartsWith(day, StringComparison.Ordinal) ? x.LastSeen : x.At).Max(StringComparer.Ordinal)!;
        return new Memory(captures[^1].Id, captures[0].App, captures[^1].Title, captures[0].At, until, captures.Count);
    }

    static List<Memory> Group(List<Seen> captures) => Together(captures).Select(Summary).OrderBy(x => x.From, StringComparer.Ordinal).ThenBy(x => x.Id).ToList();

    List<Seen>? MemoryOf(long id, out List<Seen> day)
    {
        day = new List<Seen>();
        if (Run("SELECT substr(captured_at,1,10) FROM snapshots WHERE id=$p0", id).ExecuteScalar() is not string date) return null;
        day = CapturesOn(date);
        return Together(day).First(group => group.Any(x => x.Id == id));
    }

    public OpenMemory? OpenMemory(long id)
    {
        if (MemoryOf(id, out var day) is not { } captures) return null;
        using var r = Run("SELECT app,title,captured_at,url,body FROM snapshots WHERE id=$p0", id).ExecuteReader();
        if (!r.Read()) return null;
        // What was on the screen just before and just after this moment, apart from the memory itself.
        var own = captures.Select(x => x.Id).ToHashSet();
        var place = day.FindIndex(x => x.Id == id);
        static Neighbour? Near(Seen? x) => x is null ? null : new Neighbour(x.Id, x.App, x.Title, x.At);
        return new OpenMemory(id, r.GetString(0), WindowTitle.Clean(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4),
            captures.Select(x => new Moment(x.Id, x.At)).ToList(),
            Near(day.Take(place).LastOrDefault(x => !own.Contains(x.Id))), Near(day.Skip(place).FirstOrDefault(x => !own.Contains(x.Id))));
    }

    // Removes every capture of the memory, because each one holds a version of the same text.
    public int DeleteMemory(long id) => MemoryOf(id, out _) is not { } captures ? 0 :
        Delete($"id IN ({string.Join(',', captures.Select(x => x.Id))})", "0", "", "");

    public long CountOlder(int days) => days <= 0 ? 0 :
        (long)Run("SELECT COUNT(*) FROM snapshots WHERE last_seen_at < $p0", Day(DateTime.Today.AddDays(-days))).ExecuteScalar()!;

    // The best memories for the words. A window that is open every day brings at most three days, so that it does not hide the rest.
    // The words found are marked with the characters 1 and 2, which cannot be mistaken for captured text.
    public List<Finding> Find(string query)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new List<Finding>();
        var match = string.Join(" OR ", words.Select(x => Phrase(x) + "*"));
        var found = new List<Finding>();
        // With MIN, SQLite takes the other columns from the best row of each group.
        using (var r = Run("""
            SELECT s.id,s.app,s.title,s.captured_at,COUNT(*),MIN(f.rank) AS best
            FROM snapshots_search f JOIN snapshots s ON s.id=f.rowid
            WHERE f.snapshots_search MATCH $p0 GROUP BY s.app,s.title,substr(s.captured_at,1,10)
            ORDER BY best,s.captured_at DESC
            """, match).ExecuteReader())
            while (r.Read()) found.Add(new Finding(r.GetInt64(0), r.GetString(1), WindowTitle.Clean(r.GetString(2)), r.GetString(3), "", r.GetInt32(4)));
        var shown = new Dictionary<(string, string), int>();
        return found.GroupBy(x => (x.App, Title: x.Title.ToUpperInvariant(), Day: x.At[..10]))
            .Where(x => (shown[(x.Key.App, x.Key.Title)] = shown.GetValueOrDefault((x.Key.App, x.Key.Title)) + 1) <= 3).Take(24)
            .Select(x => x.First() with { Captures = x.Sum(y => y.Captures), Text = Snippet(x.First().Id, match) }).ToList();
    }

    string Snippet(long id, string match) => Regex.Replace((string)Run("SELECT snippet(snapshots_search,2,char(1),char(2),'…',30) FROM snapshots_search WHERE snapshots_search MATCH $p0 AND rowid=$p1", match, id).ExecuteScalar()!, @"\s+", " ");

    public (List<AppTime> Apps, List<DayTime> Days) Time(DateTime first, DateTime last)
    {
        var (from, until) = (Day(first), Day(last.AddDays(1)));
        var apps = new List<AppTime>();
        using (var r = Run("SELECT app,SUM(seconds) AS total FROM activity WHERE started_at >= $p0 AND started_at < $p1 GROUP BY app ORDER BY total DESC,app", from, until).ExecuteReader())
            while (r.Read()) apps.Add(new AppTime(r.GetString(0), r.GetInt64(1)));
        var days = new List<DayTime>();
        using (var r = Run("SELECT substr(started_at,1,10) AS day,SUM(seconds) FROM activity WHERE started_at >= $p0 AND started_at < $p1 GROUP BY day ORDER BY day", from, until).ExecuteReader())
            while (r.Read()) days.Add(new DayTime(r.GetString(0), r.GetInt64(1)));
        return (apps, days);
    }

    // Names found automatically are mostly noise, so only the ones someone described count as topics.
    public List<EntityInfo> Topics()
    {
        using var r = Run("SELECT name,kind,summary,first_seen,last_seen FROM entities WHERE summary<>'' ORDER BY name").ExecuteReader();
        var topics = new List<EntityInfo>();
        while (r.Read()) topics.Add(new EntityInfo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), 0));
        return topics.ConvertAll(x => x with { SnapshotCount = (long)Run("SELECT COUNT(*) FROM snapshots_search WHERE snapshots_search MATCH $p0", Phrase(x.Name)).ExecuteScalar()! });
    }

    public bool DeleteTopic(string name)
    {
        Run("DELETE FROM snapshot_entities WHERE entity_id IN (SELECT id FROM entities WHERE name=$p0)", name).ExecuteNonQuery();
        return Run("DELETE FROM entities WHERE name=$p0", name).ExecuteNonQuery() > 0;
    }
}
