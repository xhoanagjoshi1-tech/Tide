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
    readonly string directory = Directory.CreateTempSubdirectory("tide-archive-").FullName;
    public Store Store { get; }

    public TestArchive() => Store = new Store(directory);

    SqliteConnection Open()
    {
        var db = new SqliteConnection($"Data Source={Path.Combine(directory, "tide.db")};Pooling=False");
        db.Open();
        return db;
    }

    public void AddCapture(DateTime at, string app, string title, string body)
    {
        using var db = Open();
        using var insert = db.CreateCommand();
        insert.CommandText = "INSERT INTO snapshots(captured_at,last_seen_at,app,title,body,content_hash) VALUES($at,$at,$app,$title,$body,$hash)";
        insert.Parameters.AddWithValue("$at", at.ToString("yyyy-MM-dd HH:mm:ss"));
        insert.Parameters.AddWithValue("$app", app);
        insert.Parameters.AddWithValue("$title", title);
        insert.Parameters.AddWithValue("$body", body);
        insert.Parameters.AddWithValue("$hash", Guid.NewGuid().ToString("N"));
        insert.ExecuteNonQuery();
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
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }
}
