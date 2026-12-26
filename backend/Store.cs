using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Data.Sqlite;

partial class Store : IDisposable
{
    const int SummaryLines = 100;

    public static readonly string DataDirectory = Environment.GetEnvironmentVariable("TIDE_DATA_DIR") is { Length: > 0 } path
        ? Path.GetFullPath(path)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tide");

    readonly SqliteConnection db;

    public Store(string? directory = null)
    {
        var dir = directory ?? DataDirectory;
        if (OperatingSystem.IsMacOS())
            Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        else
            Directory.CreateDirectory(dir);
        db = new SqliteConnection($"Data Source={Path.Combine(dir, "tide.db")}");
        db.Open();
        Run("PRAGMA journal_mode=WAL").ExecuteNonQuery();
        Run("""
            CREATE TABLE IF NOT EXISTS snapshots(
              id INTEGER PRIMARY KEY, captured_at TEXT NOT NULL, last_seen_at TEXT NOT NULL DEFAULT '', app TEXT NOT NULL,
              title TEXT NOT NULL, body TEXT NOT NULL, content_hash TEXT NOT NULL UNIQUE);
            CREATE INDEX IF NOT EXISTS snapshots_time ON snapshots(captured_at);
            CREATE TABLE IF NOT EXISTS entities(
              id INTEGER PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE,
              kind TEXT NOT NULL, first_seen TEXT NOT NULL, last_seen TEXT NOT NULL, summary TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS snapshot_entities(
              snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
              entity_id INTEGER NOT NULL REFERENCES entities(id) ON DELETE CASCADE,
              PRIMARY KEY(snapshot_id, entity_id));
            CREATE TABLE IF NOT EXISTS tasks(id INTEGER PRIMARY KEY, title TEXT NOT NULL, done INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS activity(
              id INTEGER PRIMARY KEY, app TEXT NOT NULL, started_at TEXT NOT NULL,
              ended_at TEXT NOT NULL, seconds INTEGER NOT NULL, snapshot_id INTEGER REFERENCES snapshots(id));
            CREATE INDEX IF NOT EXISTS activity_time ON activity(started_at);
            CREATE TABLE IF NOT EXISTS summaries(
              level TEXT NOT NULL, period TEXT NOT NULL, text TEXT NOT NULL,
              generated_at TEXT NOT NULL, PRIMARY KEY(level, period));
            CREATE VIRTUAL TABLE IF NOT EXISTS memory USING fts5(
              at UNINDEXED, app, title, body, tokenize = "unicode61 remove_diacritics 2");
            CREATE VIRTUAL TABLE IF NOT EXISTS archive_search USING fts5(
              snapshot_id UNINDEXED, at UNINDEXED, app, title, body, tokenize = "unicode61 remove_diacritics 2");
            """).ExecuteNonQuery();
        if (!HasColumn("snapshots", "last_seen_at")) Run("ALTER TABLE snapshots ADD COLUMN last_seen_at TEXT NOT NULL DEFAULT ''").ExecuteNonQuery();
        Run("UPDATE snapshots SET last_seen_at=captured_at WHERE last_seen_at='' ").ExecuteNonQuery();
        MigrateLegacyIndex();
        if ((long)Run("SELECT COUNT(*) FROM archive_search").ExecuteScalar()! == 0)
            Run("INSERT INTO archive_search(snapshot_id,at,app,title,body) SELECT id,captured_at,app,title,body FROM snapshots").ExecuteNonQuery();
    }

    bool HasColumn(string table, string column)
    {
        using var r = Run($"PRAGMA table_info({table})").ExecuteReader();
        while (r.Read()) if (r.GetString(1) == column) return true;
        return false;
    }

    void MigrateLegacyIndex()
    {
        if ((long)Run("SELECT COUNT(*) FROM snapshots").ExecuteScalar()! != 0) return;
        var old = new List<(string At, string App, string Title, string Body)>();
        using (var r = Run("SELECT at,app,title,body FROM memory").ExecuteReader())
            while (r.Read()) old.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        foreach (var row in old)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.App + "\0" + row.Title + "\0" + row.Body)));
            Run("INSERT OR IGNORE INTO snapshots(captured_at,last_seen_at,app,title,body,content_hash) VALUES($p0,$p0,$p1,$p2,$p3,$p4)", row.At, row.App, row.Title, row.Body, hash).ExecuteNonQuery();
        }
    }

    SqliteCommand Run(string sql, params object[] args)
    {
        var cmd = db.CreateCommand(); cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue($"$p{i}", args[i] ?? DBNull.Value);
        return cmd;
    }

    public bool Add(string app, string title, string body)
    {
        var now = DateTime.Now;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(app + "\0" + title + "\0" + body)));
        if (Run("UPDATE snapshots SET last_seen_at=$p0 WHERE content_hash=$p1", now.ToString("yyyy-MM-dd HH:mm:ss"), hash).ExecuteNonQuery() > 0) return false;
        using var tx = db.BeginTransaction();
        using var insert = Run("INSERT OR IGNORE INTO snapshots(captured_at,last_seen_at,app,title,body,content_hash) VALUES($p0,$p0,$p1,$p2,$p3,$p4)", now.ToString("yyyy-MM-dd HH:mm:ss"), app, title, body, hash);
        insert.Transaction = tx;
        var added = insert.ExecuteNonQuery() == 1;
        if (!added) { tx.Commit(); return false; }
        using var idCommand = Run("SELECT last_insert_rowid()"); idCommand.Transaction = tx;
        var id = (long)idCommand.ExecuteScalar()!;
        using (var fts = Run("INSERT INTO memory VALUES($p0,$p1,$p2,$p3)", now.ToString("yyyy-MM-dd HH:mm:ss"), app, title, body)) { fts.Transaction = tx; fts.ExecuteNonQuery(); }
        using (var fts = Run("INSERT INTO archive_search(snapshot_id,at,app,title,body) VALUES($p0,$p1,$p2,$p3,$p4)", id, now.ToString("yyyy-MM-dd HH:mm:ss"), app, title, body)) { fts.Transaction = tx; fts.ExecuteNonQuery(); }
        IndexEntities(id, app, title, body, now, tx);
        tx.Commit(); return true;
    }

    public void TrackActivity(string app, int sampleSeconds)
    {
        var current = DateTime.Now;
        var now = current.AddTicks(-(current.Ticks % TimeSpan.TicksPerSecond));
        using var r = Run("SELECT id,ended_at,app FROM activity ORDER BY id DESC LIMIT 1").ExecuteReader();
        long lastId = -1; DateTime ended = default;
        if (r.Read()) { lastId = r.GetInt64(0); DateTime.TryParse(r.GetString(1), out ended); }
        var sameApp = lastId >= 0 && r.GetString(2) == app;
        r.Close();
        if (lastId >= 0 && now == ended) return;
        var elapsed = lastId < 0 ? sampleSeconds : (int)Math.Clamp((now - ended).TotalSeconds, 1, 10);
        if (sameApp && (now - ended).TotalSeconds <= 10)
            Run("UPDATE activity SET ended_at=$p0,seconds=seconds+$p1,app=$p2 WHERE id=$p3", now.ToString("yyyy-MM-dd HH:mm:ss"), elapsed, app, lastId).ExecuteNonQuery();
        else
            Run("INSERT INTO activity(app,started_at,ended_at,seconds) VALUES($p0,$p1,$p1,$p2)", app, now.ToString("yyyy-MM-dd HH:mm:ss"), Math.Min(elapsed, sampleSeconds)).ExecuteNonQuery();
    }

    void IndexEntities(long snapshotId, string app, string title, string body, DateTime now, SqliteTransaction tx)
    {
        var candidates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var haystack = title + "\n" + body;
        foreach (Match m in Regex.Matches(haystack, @"(?<!\w)(?:[A-Z][\p{L}\p{N}_-]{2,})(?:\s+[A-Z][\p{L}\p{N}_-]{2,}){0,2}"))
        {
            var name = Regex.Replace(m.Value.Trim(), @"\s+", " ");
            if (name.Length > 70 || new[] { "The", "This", "That", "Today", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" }.Contains(name)) continue;
            candidates[name] = "topic";
        }
        if (title.Length is > 2 and <= 100) candidates[title.Trim()] = Category(app) switch { "Programim" => "project", "Komunikim" => "topic", _ => "document" };
        foreach (var (name, kind) in candidates.Take(80))
        {
            using (var up = Run("INSERT INTO entities(name,kind,first_seen,last_seen) VALUES($p0,$p1,$p2,$p2) ON CONFLICT(name) DO UPDATE SET last_seen=excluded.last_seen", name, kind, now.ToString("yyyy-MM-dd HH:mm:ss"))) { up.Transaction = tx; up.ExecuteNonQuery(); }
            using var link = Run("INSERT OR IGNORE INTO snapshot_entities SELECT $p0,id FROM entities WHERE name=$p1 COLLATE NOCASE", snapshotId, name); link.Transaction = tx; link.ExecuteNonQuery();
        }
    }

    public string Search(string query, string since = "")
    {
        var match = string.Join(" OR ", query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => $"\"{w.Replace("\"", "\"\"")}\"*"));
        if (match == "") return "Shkruaj nje fjale.";
        using var r = Run("SELECT s.id,s.captured_at,s.app,s.title,snippet(archive_search,4,'[',']','...',64) FROM archive_search JOIN snapshots s ON s.id=CAST(archive_search.snapshot_id AS INTEGER) WHERE archive_search MATCH $p0 AND s.captured_at >= $p1 ORDER BY rank LIMIT 20", match, since).ExecuteReader();
        var results = new List<string>(); while (r.Read()) results.Add($"ID {r.GetInt64(0)} | {r.GetString(1)} | {Category(r.GetString(2))} | {r.GetString(2)} | {r.GetString(3)}\n  {r.GetString(4)}");
        return results.Count == 0 ? "Asnje rezultat." : string.Join("\n\n", results);
    }

    public string Open(string query)
    {
        using var r = Run("SELECT captured_at,app,title,body FROM snapshots WHERE id=$p0 OR content_hash LIKE $p1 ORDER BY id DESC LIMIT 1", long.TryParse(query, out var id) ? id : -1, query + "%").ExecuteReader();
        return r.Read() ? $"{r.GetString(0)} | {r.GetString(1)} | {r.GetString(2)}\n\n{r.GetString(3)}" : "Kapja nuk u gjet.";
    }

    public string Entities(string query = "")
    {
        using var r = Run("SELECT name,kind,first_seen,last_seen,(SELECT COUNT(*) FROM snapshot_entities se WHERE se.entity_id=e.id) FROM entities e WHERE name LIKE $p0 ORDER BY last_seen DESC LIMIT 50", "%" + query + "%").ExecuteReader();
        var rows = new List<string>(); while (r.Read()) rows.Add($"{r.GetString(0)} [{r.GetString(1)}] — {r.GetInt32(4)} kapje, {r.GetString(2)} deri {r.GetString(3)}");
        return rows.Count == 0 ? "Ende nuk ka entitete të indeksuara." : string.Join("\n", rows);
    }

    public List<EntityInfo> ListEntities(string query = "")
    {
        using var r = Run("SELECT e.name,e.kind,e.summary,e.first_seen,e.last_seen,COUNT(se.snapshot_id) FROM entities e LEFT JOIN snapshot_entities se ON se.entity_id=e.id WHERE e.name LIKE $p0 GROUP BY e.id ORDER BY COUNT(se.snapshot_id) DESC,e.last_seen DESC LIMIT 100", "%" + query + "%").ExecuteReader();
        var items = new List<EntityInfo>();
        while (r.Read()) items.Add(new EntityInfo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5)));
        return items;
    }

    public string SaveEntity(string name, string kind, string summary)
    {
        name = Regex.Replace(name.Trim(), @"\s+", " ");
        kind = kind.Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 120) return "Emri duhet të ketë 2 deri në 120 karaktere.";
        if (!new[] { "person", "project", "topic", "tool", "org", "document" }.Contains(kind)) return "Lloji nuk njihet.";
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        Run("INSERT INTO entities(name,kind,first_seen,last_seen,summary) VALUES($p0,$p1,$p2,$p2,$p3) ON CONFLICT(name) DO UPDATE SET kind=excluded.kind,summary=excluded.summary,last_seen=excluded.last_seen", name, kind, now, summary.Trim()).ExecuteNonQuery();
        Run("INSERT OR IGNORE INTO snapshot_entities(snapshot_id,entity_id) SELECT s.id,e.id FROM snapshots s JOIN entities e ON e.name=$p0 COLLATE NOCASE WHERE s.title LIKE $p1 OR s.body LIKE $p1", name, "%" + name + "%").ExecuteNonQuery();
        return $"Entiteti «{name}» u ruajt.";
    }

    public string Entity(string name)
    {
        using var r = Run("SELECT s.captured_at,s.app,s.title,s.body FROM snapshots s JOIN snapshot_entities se ON se.snapshot_id=s.id JOIN entities e ON e.id=se.entity_id WHERE e.name = $p0 ORDER BY s.captured_at DESC LIMIT 10", name).ExecuteReader();
        var rows = new List<string>(); while (r.Read()) rows.Add($"{r.GetString(0)} | {r.GetString(1)} | {r.GetString(2)}\n{r.GetString(3)[..Math.Min(450, r.GetString(3).Length)]}");
        return rows.Count == 0 ? "Nuk u gjet aktivitet për entitetin." : string.Join("\n\n", rows);
    }

    public string Summarize(string level, string period)
    {
        if (level is not ("day" or "week")) return "Niveli duhet të jetë day ose week.";
        string from, to;
        if (level == "day") { if (!DateTime.TryParse(period, out var day)) return "Përdor datën yyyy-MM-dd."; from = day.Date.ToString("yyyy-MM-dd"); to = day.Date.AddDays(1).ToString("yyyy-MM-dd"); }
        else { if (!Regex.IsMatch(period, @"^\d{4}-W\d{2}$") || !int.TryParse(period[6..], out var wk)) return "Përdor formatin yyyy-Www."; var jan4 = new DateTime(int.Parse(period[..4]), 1, 4); var start = jan4.AddDays(-(int)(jan4.DayOfWeek == DayOfWeek.Sunday ? 6 : jan4.DayOfWeek - DayOfWeek.Monday)).AddDays((wk - 1) * 7); from = start.ToString("yyyy-MM-dd"); to = start.AddDays(7).ToString("yyyy-MM-dd"); }
        using var r = Run("SELECT app,title,substr(body,1,260),captured_at FROM snapshots WHERE captured_at >= $p0 AND captured_at < $p1 ORDER BY captured_at", from, to).ExecuteReader();
        var lines = new List<string>(); var apps = new Dictionary<string,int>();
        while (r.Read()) { apps[r.GetString(0)] = apps.GetValueOrDefault(r.GetString(0)) + 1; var line = $"{r.GetString(3)} — {r.GetString(0)}: {r.GetString(1)}. {Regex.Replace(r.GetString(2), @"\s+", " ")}"; lines.Add(line); }
        if (lines.Count == 0) return "Nuk ka kapje për këtë periudhë.";
        var shown = Spread(lines, SummaryLines);
        var note = shown.Count < lines.Count ? $"\nShfaqen {shown.Count} kapje të shpërndara në gjithë periudhën." : "";
        var facts = $"Përmbledhje {level} {period}\nKapje: {lines.Count}\nAplikacione: {string.Join(", ", apps.OrderByDescending(x => x.Value).Select(x => $"{x.Key} ({x.Value})"))}{note}\n\n" + string.Join("\n", shown);
        var summary = LocalSummary(facts) ?? facts;
        Run("INSERT INTO summaries VALUES($p0,$p1,$p2,$p3) ON CONFLICT(level,period) DO UPDATE SET text=excluded.text,generated_at=excluded.generated_at", level, period, summary, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).ExecuteNonQuery();
        return summary;
    }

    // Picks evenly spaced items, always keeping the first and last, so a long period is covered end to end.
    internal static List<T> Spread<T>(List<T> items, int max) => items.Count <= max ? items
        : Enumerable.Range(0, max).Select(i => items[(int)((long)i * (items.Count - 1) / (max - 1))]).ToList();

    static string? LocalSummary(string facts)
    {
        var model = Environment.GetEnvironmentVariable("TIDE_OLLAMA_MODEL");
        if (string.IsNullOrWhiteSpace(model)) return null;
        var endpoint = Environment.GetEnvironmentVariable("TIDE_OLLAMA_URL") ?? "http://127.0.0.1:11434/api/generate";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || !(uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))) return null;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            using var response = client.PostAsJsonAsync(uri, new
            {
                model,
                stream = false,
                prompt = "Përmblidh aktivitetin e mëposhtëm në shqip me pika të shkurtra. Përmend vetëm gjëra që mbështeten drejtpërdrejt nga të dhënat. Mos shpik detaje.\n\n" + facts
            }).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            var text = json.RootElement.TryGetProperty("response", out var value) ? value.GetString()?.Trim() : null;
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch { return null; }
    }

    public string TimeReport(string from, string to)
    {
        using var r = Run("SELECT app,SUM(seconds) FROM activity WHERE started_at >= $p0 AND started_at < $p1 GROUP BY app ORDER BY SUM(seconds) DESC", from, to).ExecuteReader();
        var rows = new List<string>(); while (r.Read()) { var duration = TimeSpan.FromSeconds(r.GetInt64(1)); rows.Add($"{r.GetString(0)}: {duration.Hours + duration.Days * 24:D2}:{duration.Minutes:D2}"); }
        return rows.Count == 0 ? "Nuk ka aktivitet për këtë periudhë." : string.Join("\n", rows);
    }

    public void Wipe()
    {
        Run("DELETE FROM tasks; DELETE FROM snapshot_entities; DELETE FROM activity; DELETE FROM summaries; DELETE FROM entities; DELETE FROM snapshots; DELETE FROM memory; DELETE FROM archive_search; VACUUM;").ExecuteNonQuery();
    }
    static string Category(string app) => app.ToLower() switch { "chrome" or "msedge" or "firefox" => "Web", "slack" or "teams" or "ms-teams" or "outlook" => "Komunikim", "code" or "idea64" or "devenv" => "Programim", "winword" or "excel" => "Dokumente", _ => "Tjeter" };
    public void Dispose() => db.Dispose();
}

record EntityInfo(string Name, string Kind, string Summary, string FirstSeen, string LastSeen, long SnapshotCount);
