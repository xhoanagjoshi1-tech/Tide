using System.Numerics;
using System.Runtime.InteropServices;
using SQLitePCL;

// What the model has read, kept in the archive. Each different passage is stored once, as a direction and never as text.
// Triggers in the database remove it together with the last capture that contains it.
partial class Store
{
    public long Unread => (long)Run("SELECT COUNT(*) FROM unread").ExecuteScalar()!;

    // The newest captures the model has not read yet.
    public List<(long Id, string Title, string Body)> NextUnread(int count)
    {
        using var r = Run("SELECT id,title,body FROM unread JOIN snapshots ON id=snapshot_id ORDER BY snapshot_id DESC LIMIT $p0", count).ExecuteReader();
        var captures = new List<(long, string, string)>();
        while (r.Read()) captures.Add((r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return captures;
    }

    public bool HasPassage(long passage) => Run("SELECT 1 FROM passages WHERE id=$p0", passage).ExecuteScalar() != null;

    public void SaveMeaning(IEnumerable<(long Capture, IEnumerable<long> Passages)> read, Dictionary<long, sbyte[]> directions)
    {
        using var tx = db.BeginTransaction();
        foreach (var (capture, passages) in read)
        {
            // The capture may have been deleted while the model was reading it.
            if (Run("DELETE FROM unread WHERE snapshot_id=$p0", capture).ExecuteNonQuery() == 0) continue;
            foreach (var passage in passages)
            {
                if (directions.TryGetValue(passage, out var direction))
                    Run("INSERT OR IGNORE INTO passages VALUES($p0,$p1)", passage, MemoryMarshal.AsBytes(direction.AsSpan()).ToArray()).ExecuteNonQuery();
                Run("INSERT OR IGNORE INTO snapshot_passages SELECT $p0,id FROM passages WHERE id=$p1", capture, passage).ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    // Everything is read again if the model is installed once more.
    public void ForgetMeaning()
    {
        Run("BEGIN IMMEDIATE; DELETE FROM snapshot_passages; DELETE FROM passages; INSERT OR IGNORE INTO unread SELECT id FROM snapshots; COMMIT;").ExecuteNonQuery();
        Run("PRAGMA wal_checkpoint(TRUNCATE)").ExecuteNonQuery();
    }

    void AddByMeaning(sbyte[] meaning, string since, string until, Func<string, bool>? allowed, Dictionary<long, double> covered, Dictionary<(string, string, string), Candidate> found)
    {
        // The closest passage of each capture that was found by its words.
        using (var read = Run("SELECT id,vector FROM snapshot_passages JOIN passages ON id=passage_id WHERE snapshot_id=$p0", 0L))
            foreach (var candidate in found.Values)
            {
                read.Parameters[0].Value = candidate.Id;
                using var r = read.ExecuteReader();
                while (r.Read())
                    if (Likeness(meaning, raw.sqlite3_column_blob(r.Handle!, 1)) is var likeness && likeness > candidate.Likeness)
                        (candidate.Likeness, candidate.Passage) = (likeness, r.GetInt64(0));
            }

        var closest = new PriorityQueue<long, double>();
        using (var r = Run("SELECT id,vector FROM passages").ExecuteReader())
            while (r.Read())
                if (Likeness(meaning, raw.sqlite3_column_blob(r.Handle!, 1)) is var likeness && likeness >= CloseEnough)
                {
                    closest.Enqueue(r.GetInt64(0), likeness);
                    if (closest.Count > Considered) closest.Dequeue();
                }

        using var places = Run("SELECT id,app,title,captured_at FROM snapshot_passages JOIN snapshots ON id=snapshot_id WHERE passage_id=$p0 AND captured_at >= $p1 AND captured_at < $p2 ORDER BY snapshot_id DESC LIMIT 100", 0L, since, until);
        while (closest.TryDequeue(out var passage, out var likeness))
        {
            places.Parameters[0].Value = passage;
            using var r = places.ExecuteReader();
            while (r.Read())
            {
                if (allowed?.Invoke(r.GetString(1)) == false) continue;
                var candidate = new Candidate
                {
                    Id = r.GetInt64(0), App = r.GetString(1), Title = WindowTitle.Clean(r.GetString(2)), At = r.GetString(3),
                    Words = covered.GetValueOrDefault(r.GetInt64(0)), Likeness = likeness, Passage = passage
                };
                if (!found.TryGetValue(candidate.Memory, out var known) || candidate.Score > known.Score) found[candidate.Memory] = candidate;
            }
        }
    }

    string PassageText(long capture, long passage)
    {
        using var r = Run("SELECT title,body FROM snapshots WHERE id=$p0", capture).ExecuteReader();
        return r.Read() && Passages.Of(r.GetString(0), r.GetString(1)).TryGetValue(passage, out var text) ? string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : "";
    }

    // The cosine of the angle between two directions: 1 for the same meaning, near 0 for unrelated ones.
    internal static double Likeness(ReadOnlySpan<sbyte> a, ReadOnlySpan<sbyte> b)
    {
        var sum = Vector<int>.Zero;
        var i = 0;
        for (; i <= a.Length - Vector<sbyte>.Count; i += Vector<sbyte>.Count)
        {
            Vector.Widen(new Vector<sbyte>(a[i..]), out var a1, out var a2);
            Vector.Widen(new Vector<sbyte>(b[i..]), out var b1, out var b2);
            Vector.Widen(a1 * b1, out var low1, out var high1);
            Vector.Widen(a2 * b2, out var low2, out var high2);
            sum += low1 + high1 + low2 + high2;
        }
        var total = Vector.Sum(sum);
        for (; i < a.Length; i++) total += a[i] * b[i];
        return total / (double)(LanguageModel.Length * LanguageModel.Length);
    }

    static double Likeness(ReadOnlySpan<sbyte> a, ReadOnlySpan<byte> b) => Likeness(a, MemoryMarshal.Cast<byte, sbyte>(b));
}
