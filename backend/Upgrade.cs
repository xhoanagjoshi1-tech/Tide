using Microsoft.Data.Sqlite;

partial class Store
{
    const long SchemaVersion = 3;

    void Upgrade()
    {
        if (Version() >= SchemaVersion) return;
        StoreTextOnce();
        AddMeaning();
    }

    // Earlier versions kept every text three times: in snapshots and in two full-text tables.
    // Now snapshots owns the text and the search index only refers to it.
    void StoreTextOnce()
    {
        if (Version() >= 2) return;
        var hadCopies = false;
        using (var tx = db.BeginTransaction())
        {
            // Another Tide process may have finished the upgrade while this one waited for the lock.
            if (Version() >= 2) return;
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
            Run("PRAGMA user_version=2").ExecuteNonQuery();
            tx.Commit();
        }
        // Only returns disk space, so another process holding the file is not a reason to stop.
        if (hadCopies) try { Run("VACUUM; PRAGMA wal_checkpoint(TRUNCATE);").ExecuteNonQuery(); } catch (SqliteException) { }
    }

    // The words of the archive, and what the model has read of it. A passage is kept while some capture contains it.
    void AddMeaning()
    {
        using var tx = db.BeginTransaction();
        if (Version() >= 3) return;
        Run("""
            CREATE VIRTUAL TABLE vocabulary USING fts5vocab(snapshots_search, row);
            CREATE TABLE passages(id INTEGER PRIMARY KEY, vector BLOB NOT NULL);
            CREATE TABLE snapshot_passages(snapshot_id INTEGER NOT NULL, passage_id INTEGER NOT NULL, PRIMARY KEY(snapshot_id, passage_id)) WITHOUT ROWID;
            CREATE INDEX snapshot_passages_passage ON snapshot_passages(passage_id);
            CREATE TABLE unread(snapshot_id INTEGER PRIMARY KEY);
            INSERT INTO unread SELECT id FROM snapshots;
            CREATE TRIGGER snapshots_unread AFTER INSERT ON snapshots BEGIN
              INSERT INTO unread VALUES(new.id);
            END;
            CREATE TRIGGER snapshots_forgotten AFTER DELETE ON snapshots BEGIN
              DELETE FROM unread WHERE snapshot_id=old.id;
              DELETE FROM passages WHERE id IN (SELECT passage_id FROM snapshot_passages WHERE snapshot_id=old.id)
                AND NOT EXISTS (SELECT 1 FROM snapshot_passages WHERE passage_id=passages.id AND snapshot_id<>old.id);
              DELETE FROM snapshot_passages WHERE snapshot_id=old.id;
            END;
            PRAGMA user_version=3;
            """).ExecuteNonQuery();
        tx.Commit();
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
