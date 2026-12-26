using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

// Runs before any Tide type loads, so no test can open the developer's real archive.
static class IsolatedData
{
    [ModuleInitializer]
    internal static void Use() => Environment.SetEnvironmentVariable("TIDE_DATA_DIR", Directory.CreateTempSubdirectory("tide-tests-").FullName);
}

sealed class TestArchive : IDisposable
{
    readonly string directory;
    readonly bool keep;
    public Store Store { get; }

    public TestArchive(string? existing = null, bool keep = false)
    {
        directory = existing ?? Directory.CreateTempSubdirectory("tide-archive-").FullName;
        this.keep = keep;
        Store = new Store(directory);
    }

    SqliteConnection Open()
    {
        var db = new SqliteConnection($"Data Source={Path.Combine(directory, "tide.db")};Pooling=False");
        db.Open();
        // As in Store: without it, a page that is split keeps a copy of the text it moved.
        using var secure = db.CreateCommand();
        secure.CommandText = "PRAGMA secure_delete=ON";
        secure.ExecuteNonQuery();
        return db;
    }

    public void AddCapture(DateTime at, string app, string title, string body, DateTime? lastSeen = null)
    {
        using var db = Open();
        Insert(db, at, app, title, body, lastSeen);
    }

    public void AddCaptures(IEnumerable<(DateTime At, string App, string Title, string Body)> captures)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        foreach (var x in captures) Insert(db, x.At, x.App, x.Title, x.Body, null);
        tx.Commit();
    }

    static void Insert(SqliteConnection db, DateTime at, string app, string title, string body, DateTime? lastSeen)
    {
        using var insert = db.CreateCommand();
        insert.CommandText = "INSERT INTO snapshots(captured_at,last_seen_at,app,title,body,content_hash) VALUES($at,$seen,$app,$title,$body,$hash)";
        insert.Parameters.AddWithValue("$at", at.ToString("yyyy-MM-dd HH:mm:ss"));
        insert.Parameters.AddWithValue("$seen", (lastSeen ?? at).ToString("yyyy-MM-dd HH:mm:ss"));
        insert.Parameters.AddWithValue("$app", app);
        insert.Parameters.AddWithValue("$title", title);
        insert.Parameters.AddWithValue("$body", body);
        insert.Parameters.AddWithValue("$hash", Guid.NewGuid().ToString("N"));
        insert.ExecuteNonQuery();
    }

    public long Count(string source)
    {
        using var db = Open();
        using var select = db.CreateCommand();
        select.CommandText = "SELECT COUNT(*) FROM " + source;
        return (long)select.ExecuteScalar()!;
    }

    public void Checkpoint() => Execute("PRAGMA wal_checkpoint(TRUNCATE)");

    public void Execute(string sql)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    // Everything on disk, including pages SQLite no longer uses.
    public string Bytes()
    {
        var text = new System.Text.StringBuilder();
        foreach (var file in Directory.GetFiles(directory, "tide.db*"))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.EndsWith("-shm")) continue;
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            text.Append(reader.ReadToEnd());
        }
        return text.ToString();
    }

    public Dictionary<string, long> SecondsByApp()
    {
        using var db = Open();
        using var select = db.CreateCommand();
        select.CommandText = "SELECT app,SUM(seconds) FROM activity GROUP BY app";
        using var rows = select.ExecuteReader();
        var totals = new Dictionary<string, long>();
        while (rows.Read()) totals[rows.GetString(0)] = rows.GetInt64(1);
        return totals;
    }

    public void Dispose()
    {
        Store.Dispose();
        if (keep) return;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }
}
