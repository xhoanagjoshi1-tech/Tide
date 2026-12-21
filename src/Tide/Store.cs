using System.IO;
using Microsoft.Data.Sqlite;

class Store : IDisposable
{
    readonly SqliteConnection db;

    public Store()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tide");
        Directory.CreateDirectory(dir);
        db = new SqliteConnection($"Data Source={Path.Combine(dir, "tide.db")}");
        db.Open();
        Run("""
            CREATE VIRTUAL TABLE IF NOT EXISTS memory USING fts5(
              at UNINDEXED, app, title, body, tokenize = "unicode61 remove_diacritics 2")
            """).ExecuteNonQuery();
    }

    SqliteCommand Run(string sql, params object[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue($"$p{i}", args[i]);
        return cmd;
    }

    public void Add(string app, string title, string body) =>
        Run("INSERT INTO memory VALUES (datetime('now','localtime'), $p0, $p1, $p2)", app, title, body)
            .ExecuteNonQuery();

    public void Search(string query)
    {
        var match = string.Join(" ", query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => $"\"{w.Replace("\"", "\"\"")}\"*"));
        if (match == "") return;
        using var r = Run("""
            SELECT at, app, title, snippet(memory, 3, '[', ']', '...', 20)
            FROM memory WHERE memory MATCH $p0 ORDER BY rank LIMIT 10
            """, match).ExecuteReader();
        while (r.Read())
            Console.WriteLine($"{r.GetString(0)} | {Category(r.GetString(1))} | {r.GetString(1)} | {r.GetString(2)}\n  {r.GetString(3)}\n");
    }

    public void Wipe() => Run("DELETE FROM memory; VACUUM;").ExecuteNonQuery();

    static string Category(string app) => app.ToLower() switch
    {
        "chrome" or "msedge" or "firefox" => "Web",
        "slack" or "teams" or "ms-teams" or "outlook" => "Komunikim",
        "code" or "idea64" => "Programim",
        "winword" or "excel" => "Dokumente",
        _ => "Tjeter"
    };

    public void Dispose() => db.Dispose();
}