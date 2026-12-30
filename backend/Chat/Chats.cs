using System.Text.Json;

// One memory that was sent, or for a day the time and the number of memories. Source is "tide:<id>" or "day:<from>:<to>".
sealed record Piece(string Source, string App, string Title, string At, List<string> Texts);
sealed record Sent(string Tool, string Query, string From, string To, List<Piece> Pieces);
// Id is the capture that opens. It is 0 for time, which has From and To instead.
sealed record Source(int Number, long Id, string App, string Title, string At, string From, string To, string Passage)
{
    public static long? Memory(string source) => source.StartsWith("tide:", StringComparison.Ordinal) && long.TryParse(source[5..], out var id) ? id : null;
    public static (string First, string Last)? Period(string source) => source.Split(':') is ["day", var first, var last] ? (first, last) : null;
}
sealed record Segment(string Text, List<int> Sources);
sealed record Answer(List<Segment> Segments, List<Source> Sources, List<Sent> Sent, long Tokens, bool Unfinished);
sealed record Exchange(long Id, string At, string Question, Answer Answer);
sealed record ChatInfo(long Id, string Title, string At, long Questions);

// Conversations are kept only in the archive of this computer. A conversation goes together with any memory that was
// sent for it, also one that the answer does not mention.
partial class Store
{
    const string ChatTables = """
        CREATE TABLE IF NOT EXISTS chats(id INTEGER PRIMARY KEY, title TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS chat_exchanges(
          id INTEGER PRIMARY KEY, chat_id INTEGER NOT NULL, asked_at TEXT NOT NULL, question TEXT NOT NULL, answer TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS chat_exchanges_chat ON chat_exchanges(chat_id);
        CREATE TABLE IF NOT EXISTS chat_memories(snapshot_id INTEGER NOT NULL, chat_id INTEGER NOT NULL, PRIMARY KEY(snapshot_id, chat_id)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS chat_days(chat_id INTEGER NOT NULL, first_day TEXT NOT NULL, last_day TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS chat_questions(day TEXT PRIMARY KEY, count INTEGER NOT NULL);
        CREATE TRIGGER IF NOT EXISTS chats_forgotten AFTER DELETE ON snapshots BEGIN
          DELETE FROM chats WHERE id IN (SELECT chat_id FROM chat_memories WHERE snapshot_id=old.id);
        END;
        CREATE TRIGGER IF NOT EXISTS chats_removed AFTER DELETE ON chats BEGIN
          DELETE FROM chat_exchanges WHERE chat_id=old.id;
          DELETE FROM chat_memories WHERE chat_id=old.id;
          DELETE FROM chat_days WHERE chat_id=old.id;
        END;
        """;

    const string ChatsOfPeriod = "id IN (SELECT chat_id FROM chat_days WHERE first_day < $p1 AND last_day >= $p0)";
    const string ChatsTooOld = "updated_at < $p0 OR id IN (SELECT chat_id FROM chat_days WHERE first_day < $p0)";

    public List<ChatInfo> Chats()
    {
        using var r = Run("SELECT id,title,updated_at,(SELECT COUNT(*) FROM chat_exchanges WHERE chat_id=chats.id) FROM chats ORDER BY updated_at DESC,id DESC").ExecuteReader();
        var chats = new List<ChatInfo>();
        while (r.Read()) chats.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3)));
        return chats;
    }

    // Empty when the conversation was deleted.
    public List<Exchange> Chat(long id)
    {
        using var r = Run("SELECT id,asked_at,question,answer FROM chat_exchanges WHERE chat_id=$p0 ORDER BY id", id).ExecuteReader();
        var exchanges = new List<Exchange>();
        while (r.Read()) exchanges.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), JsonSerializer.Deserialize<Answer>(r.GetString(3))!));
        return exchanges;
    }

    // Starts a new conversation when chat is 0. Returns 0 when a memory that was sent, or the conversation itself, was deleted
    // while Claude was answering: then nothing is kept.
    public long SaveExchange(long chat, string question, Answer answer, IReadOnlyCollection<long> memories, IEnumerable<(string First, string Last)> days)
    {
        using var tx = db.BeginTransaction();
        if (memories.Any(id => Run("SELECT 1 FROM snapshots WHERE id=$p0", id).ExecuteScalar() == null)) return 0;
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        if (chat == 0) chat = (long)Run("INSERT INTO chats(title,updated_at) VALUES($p0,$p1) RETURNING id", question, now).ExecuteScalar()!;
        else if (Run("UPDATE chats SET updated_at=$p1 WHERE id=$p0", chat, now).ExecuteNonQuery() == 0) return 0;
        Run("INSERT INTO chat_exchanges(chat_id,asked_at,question,answer) VALUES($p0,$p1,$p2,$p3)", chat, now, question, JsonSerializer.Serialize(answer)).ExecuteNonQuery();
        foreach (var id in memories) Run("INSERT OR IGNORE INTO chat_memories VALUES($p0,$p1)", id, chat).ExecuteNonQuery();
        foreach (var (first, last) in days) Run("INSERT INTO chat_days VALUES($p0,$p1,$p2)", chat, first, last).ExecuteNonQuery();
        tx.Commit();
        return chat;
    }

    // Without an id every conversation is deleted.
    public int DeleteChats(long? id)
    {
        var deleted = id is { } one ? Run("DELETE FROM chats WHERE id=$p0", one).ExecuteNonQuery() : Run("DELETE FROM chats WHERE 1").ExecuteNonQuery();
        Run("PRAGMA wal_checkpoint(TRUNCATE)").ExecuteNonQuery();
        return deleted;
    }

    public long QuestionsToday => Run("SELECT count FROM chat_questions WHERE day=$p0", Day(DateTime.Today)).ExecuteScalar() as long? ?? 0;

    // Counted before the question is sent, because an answer that breaks off is paid for as well.
    public bool CountQuestion(int limit) =>
        Run("INSERT INTO chat_questions VALUES($p0,1) ON CONFLICT(day) DO UPDATE SET count=count+1 WHERE count<$p1", Day(DateTime.Today), limit).ExecuteNonQuery() > 0;

    public (string App, string Title, string At, string Url, string Body)? Capture(long id)
    {
        using var r = Run("SELECT app,title,captured_at,url,body FROM snapshots WHERE id=$p0", id).ExecuteReader();
        return r.Read() ? (r.GetString(0), WindowTitle.Clean(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4)) : null;
    }

    public List<Memory> MemoriesOn(DateTime day) => Group(CapturesOn(Day(day)));

    public List<string> TrackedApps()
    {
        using var r = Run("SELECT DISTINCT app FROM activity ORDER BY app COLLATE NOCASE").ExecuteReader();
        var apps = new List<string>();
        while (r.Read()) apps.Add(r.GetString(0));
        return apps;
    }
}
