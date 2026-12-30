using System.Globalization;

partial class Store
{
    // Text first seen earlier but shown again inside the period was on screen then too, so it counts.
    const string InPeriod = "((captured_at >= $p0 AND captured_at < $p1) OR (last_seen_at >= $p0 AND last_seen_at < $p1))";

    static string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public long CountPeriod(DateTime first, DateTime last) =>
        (long)Run($"SELECT COUNT(*) FROM snapshots WHERE {InPeriod}", Day(first), Day(last.AddDays(1))).ExecuteScalar()!;

    public int DeletePeriod(DateTime first, DateTime last) =>
        Delete(InPeriod, "started_at < $p1 AND ended_at >= $p0", ChatsOfPeriod, Day(first), Day(last.AddDays(1)));

    public int ApplyRetention(int days) => days <= 0 ? 0 :
        Delete("last_seen_at < $p0", "ended_at < $p0", ChatsTooOld, Day(DateTime.Today.AddDays(-days)), "");

    const string KeepSecure = "INSERT INTO snapshots_search(snapshots_search, rank) VALUES('secure-delete', 1);";
    const string DeleteFast = "INSERT INTO snapshots_search(snapshots_search, rank) VALUES('secure-delete', 0);";

    int Delete(string captures, string activity, string chats, string from, string until)
    {
        int deleted;
        using (var tx = db.BeginTransaction())
        {
            var affected = new List<long>();
            using (var r = Run($"SELECT DISTINCT entity_id FROM snapshot_entities WHERE snapshot_id IN (SELECT id FROM snapshots WHERE {captures})", from, until).ExecuteReader())
                while (r.Read()) affected.Add(r.GetInt64(0));
            Run($"DELETE FROM snapshot_entities WHERE snapshot_id IN (SELECT id FROM snapshots WHERE {captures})", from, until).ExecuteNonQuery();
            // The search index erases the words of each capture where they stand. For many captures it is much faster to only
            // mark them and write the whole index again, which leaves just as little behind.
            var many = (long)Run($"SELECT COUNT(*) FROM snapshots WHERE {captures}", from, until).ExecuteScalar()! > 500;
            if (many) Run(DeleteFast).ExecuteNonQuery();
            deleted = Run($"DELETE FROM snapshots WHERE {captures}", from, until).ExecuteNonQuery();
            if (many) Run("INSERT INTO snapshots_search(snapshots_search) VALUES('optimize');" + KeepSecure).ExecuteNonQuery();
            var tracked = Run($"DELETE FROM activity WHERE {activity}", from, until).ExecuteNonQuery();
            // Conversations that used a deleted capture go with it. These used the time of the period, or are too old themselves.
            var talked = Run($"DELETE FROM chats WHERE {chats}", from, until).ExecuteNonQuery();
            // Names taken only from the deleted text go with it. Entities the user described stay.
            foreach (var id in affected)
                Run("DELETE FROM entities WHERE id=$p0 AND summary='' AND NOT EXISTS (SELECT 1 FROM snapshot_entities WHERE entity_id=$p0)", id).ExecuteNonQuery();
            if (deleted + tracked > 0) Run("DELETE FROM summaries").ExecuteNonQuery();
            tx.Commit();
            if (deleted + tracked + talked == 0) return 0;
        }
        Run("PRAGMA wal_checkpoint(TRUNCATE)").ExecuteNonQuery();
        return deleted;
    }
}
