using Microsoft.Data.Sqlite;

partial class Store
{
    const long SchemaVersion = 2;

    // Earlier versions kept every text three times: in snapshots and in two full-text tables.
    // Now snapshots owns the text and the search index only refers to it.
    void Upgrade()
    {
        if (Version() >= SchemaVersion) return;
        var hadCopies = false;
        using (var tx = db.BeginTransaction())
        {
            // Another Tide process may have finished the upgrade while this one waited for the lock.
            if (Version() >= SchemaVersion) return;
            if (!HasColumn("snapshots", "last_seen_at")) Run("ALTER TABLE snapshots ADD COLUMN last_seen_at TEXT NOT NULL DEFAULT ''").ExecuteNonQuery();
            if (!HasColumn("snapshots", "url")) Run("ALTER TABLE snapshots ADD COLUMN url TEXT NOT NULL DEFAULT ''").ExecuteNonQuery();
            Run("UPDATE snapshots SET last_seen_at=captured_at WHERE last_seen_at=''").ExecuteNonQuery();
            if (hadCopies = HasColumn("memory", "body")) ImportFirstVersion();
            Run("DROP TABLE IF EXISTS memory; DROP TABLE IF EXISTS archive_search;").ExecuteNonQuery();
            MaskStoredText();
            Run("""
                CREATE VIRTUAL TABLE snapshots_search USING fts5(app, title, body, url,
                  content='snapshots', content_rowid='id', tokenize = "unicode61 remove_diacritics 2");
                INSERT INTO snapshots_search(snapshots_search, rank) VALUES('secure-delete', 1);
                INSERT INTO snapshots_search(snapshots_search) VALUES('rebuild');
                CREATE TRIGGER snapshots_added AFTER INSERT ON snapshots BEGIN
                  INSERT INTO snapshots_search(rowid,app,title,body,url) VALUES(new.id,new.app,new.title,new.body,new.url);
                END;
                CREATE TRIGGER snapshots_removed AFTER DELETE ON snapshots BEGIN
                  INSERT INTO snapshots_search(snapshots_search,rowid,app,title,body,url) VALUES('delete',old.id,old.app,old.title,old.body,old.url);
                END;
                CREATE TRIGGER snapshots_changed AFTER UPDATE OF app,title,body,url ON snapshots BEGIN
                  INSERT INTO snapshots_search(snapshots_search,rowid,app,title,body,url) VALUES('delete',old.id,old.app,old.title,old.body,old.url);
                  INSERT INTO snapshots_search(rowid,app,title,body,url) VALUES(new.id,new.app,new.title,new.body,new.url);
                END;
                """).ExecuteNonQuery();
            Run($"PRAGMA user_version={SchemaVersion}").ExecuteNonQuery();
            tx.Commit();
        }
        // Only returns disk space, so another process holding the file is not a reason to stop.
        if (hadCopies) try { Run("VACUUM; PRAGMA wal_checkpoint(TRUNCATE);").ExecuteNonQuery(); } catch (SqliteException) { }
    }

    long Version() => (long)Run("PRAGMA user_version").ExecuteScalar()!;

    bool HasColumn(string table, string column)
    {
        using var r = Run($"PRAGMA table_info({table})").ExecuteReader();
        while (r.Read()) if (r.GetString(1) == column) return true;
        return false;
    }

    void ImportFirstVersion()
    {
        var old = new List<(string At, string App, string Title, string Body)>();
        using (var r = Run("SELECT at,app,title,body FROM memory ORDER BY at").ExecuteReader())
            while (r.Read()) old.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        foreach (var row in old)
            Run("INSERT INTO snapshots(captured_at,last_seen_at,app,title,body,content_hash) VALUES($p0,$p0,$p1,$p2,$p3,$p4) ON CONFLICT(content_hash) DO UPDATE SET last_seen_at=max(last_seen_at,excluded.last_seen_at)",
                row.At, row.App, row.Title, row.Body, ContentHash(row.App, row.Title, row.Body)).ExecuteNonQuery();
    }

    void MaskStoredText()
    {
        var changed = new List<(long Id, string App, string Title, string Body)>();
        using (var r = Run("SELECT id,app,title,body FROM snapshots").ExecuteReader())
            while (r.Read())
            {
                var (title, body) = (Redactor.Clean(r.GetString(2)), Redactor.Clean(r.GetString(3)));
                if (title != r.GetString(2) || body != r.GetString(3)) changed.Add((r.GetInt64(0), r.GetString(1), title, body));
            }
        foreach (var row in changed)
            // Two captures that differed only in the secret become the same one.
            if (Run("UPDATE OR IGNORE snapshots SET title=$p1,body=$p2,content_hash=$p3 WHERE id=$p0", row.Id, row.Title, row.Body, ContentHash(row.App, row.Title, row.Body)).ExecuteNonQuery() == 0)
                Run("DELETE FROM snapshot_entities WHERE snapshot_id=$p0; DELETE FROM snapshots WHERE id=$p0;", row.Id).ExecuteNonQuery();

        var names = new List<string>();
        using (var r = Run("SELECT name FROM entities").ExecuteReader())
            while (r.Read()) if (Redactor.Clean(r.GetString(0)) != r.GetString(0)) names.Add(r.GetString(0));
        foreach (var name in names)
            Run("DELETE FROM snapshot_entities WHERE entity_id=(SELECT id FROM entities WHERE name=$p0); DELETE FROM entities WHERE name=$p0;", name).ExecuteNonQuery();
        // Summaries quote captured text and are created again on request.
        Run("DELETE FROM summaries").ExecuteNonQuery();
    }
}
