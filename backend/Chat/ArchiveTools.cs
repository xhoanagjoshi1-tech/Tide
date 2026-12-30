using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic.Models.Messages;

// What Claude can look at while it answers one question. These tools only read, and programs the person kept out are never found.
sealed partial class ArchiveTools(Store store, ChatSettings settings)
{
    const int Memories = 8, MemoryLength = 1200, PartLength = 6000, Listed = 40;
    // About twenty thousand tokens, so that one question stays cheap whatever Claude asks for.
    const int MostText = 60_000;

    // Everything that was sent, in order. The person can read it under the answer.
    public List<Sent> Sent { get; } = [];
    public HashSet<long> Used { get; } = [];
    public HashSet<(string First, string Last)> Days { get; } = [];
    int length;

    public static readonly List<ToolUnion> All =
    [
        Describe("search_memories",
            "Search the person's archive by words and by meaning. Returns up to 8 memories: one page, document or conversation on one day, with the parts of its text that fit best. Search again with other words when the first results do not answer the question.",
            new() { ["query"] = "A few telling words, in the language the text was probably written in", ["from"] = "First day, yyyy-MM-dd", ["to"] = "Last day, yyyy-MM-dd" }, "query"),
        Describe("read_memory",
            "Read the whole text of one memory found before. Long texts come in parts.",
            new() { ["id"] = "The source of the memory, such as tide:123", ["part"] = "Which part to read, 1 when left out" }, "id"),
        Describe("list_day",
            "List what was on screen on one day, in order, with the time spent in each program. Use it for questions about a day.",
            new() { ["date"] = "The day, yyyy-MM-dd" }, "date"),
        Describe("time_spent",
            "How long each program was used in a period, and in total on each day.",
            new() { ["from"] = "First day, yyyy-MM-dd", ["to"] = "Last day, yyyy-MM-dd" }, "from", "to"),
    ];

    static ToolUnion Describe(string name, string description, Dictionary<string, string> inputs, params string[] required) => new Tool
    {
        Name = name, Description = description,
        InputSchema = new() { Properties = inputs.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToElement(new { type = "string", description = x.Value })), Required = required }
    };

    // Returns what was found, or a note that says why there is nothing.
    public (Sent Found, string Note) Use(string tool, IReadOnlyDictionary<string, JsonElement> input)
    {
        string Text(string name) => input.TryGetValue(name, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? Redactor.Clean(value.ToString().Trim()) : "";
        var (query, from, to) = tool switch
        {
            "search_memories" => (Text("query"), Text("from"), Text("to")),
            "list_day" => ("", Text("date"), Text("date")),
            "time_spent" => ("", Text("from"), Text("to")),
            _ => (Text("id"), "", "")
        };
        var found = new Sent(tool, query, from, to, []);
        if (length >= MostText) return (found, "No more text can be read for this question. Answer with what you have.");
        if (Date(from) is null && (from != "" || tool is "list_day" or "time_spent") || Date(to) is null && (to != "" || tool == "time_spent") || Date(from) > Date(to))
            return (found, "Give days as yyyy-MM-dd, the first one before the last one.");

        var (pieces, note) = tool switch
        {
            "search_memories" => (Search(query, Date(from), Date(to)), "Nothing was found. Try other words or a longer period."),
            "read_memory" => (Read(query, int.TryParse(Text("part"), out var part) ? part : 1), "This memory does not exist."),
            "list_day" => (ListDay(Date(from)!.Value), "Nothing was kept on this day."),
            "time_spent" => (Time(Date(from)!.Value, Date(to)!.Value), "No time was tracked in this period."),
            _ => ([], "There is no such tool.")
        };
        // The last result may be cut, but at least one always fits.
        foreach (var piece in pieces)
        {
            if (length >= MostText) break;
            found.Pieces.Add(piece);
            length += piece.Title.Length + piece.Texts.Sum(x => x.Length);
            if (Source.Memory(piece.Source) is { } memory) Used.Add(memory);
            else if (Source.Period(piece.Source) is { } period) Days.Add(period);
        }
        if (found.Pieces.Count > 0) Sent.Add(found);
        return (found, found.Pieces.Count > 0 ? "" : note);
    }

    static DateTime? Date(string text) => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    static string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    List<Piece> Search(string query, DateTime? from, DateTime? to)
    {
        var pieces = new List<Piece>();
        var words = store.Forms(query);
        foreach (var finding in store.Find(query, Meaning.Of(query), from is { } first ? Day(first) : "", 30, to is { } last && last < DateTime.MaxValue.Date ? Day(last.AddDays(1)) : "", settings.MaySend))
            if (pieces.Count < Memories && Open(finding.Id) is { } memory)
                pieces.Add(memory.Piece with { Texts = Fitting(memory.Texts, words, finding.ByMeaning ? finding.Text : "") });
        return pieces;
    }

    // A page of a site that must not be captured is not sent either, when it was captured before that was decided.
    bool MaySend((string App, string Title, string At, string Url, string Body) capture) => settings.MaySend(capture.App) && CapturePolicy.Allows(capture.App, capture.Title, capture.Url);

    // Text kept before Tide learned to recognise a secret is cleaned once more on its way out.
    (Piece Piece, List<string> Texts)? Open(long id)
    {
        if (store.Capture(id) is not { } capture || !MaySend(capture)) return null;
        var texts = Passages.Cut(Redactor.Clean(capture.Body));
        // What follows the question mark in an address can hold a key, and says little about the page.
        if (CapturePolicy.IsPage(capture.Url, out var page)) texts.Insert(0, "Adresa: " + Redactor.Clean(page.GetLeftPart(UriPartial.Path)));
        return (new($"tide:{id}", capture.App, Redactor.Clean(capture.Title), capture.At, []), texts);
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();

    // A short text is sent whole. From a long one come the passages that have the most of the words asked for, with those around them.
    static List<string> Fitting(List<string> texts, List<string> words, string closest)
    {
        if (texts.Sum(x => x.Length) <= MemoryLength) return texts;
        var scores = texts.ConvertAll(text =>
        {
            var found = Word().Matches(Words.Fold(text)).Select(x => x.Value).ToHashSet();
            double score = words.Count(word => word.Split(' ').All(part => found.Any(x => part.Length > 2 ? x.StartsWith(part, StringComparison.Ordinal) : x == part)));
            return closest != "" && string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) == closest ? score + 10 : score;
        });
        double Near(int i) => i >= 0 && i < scores.Count ? scores[i] / 4 : 0;
        var chosen = new SortedSet<int>();
        var total = 0;
        foreach (var i in Enumerable.Range(0, texts.Count).OrderByDescending(i => scores[i] + Near(i - 1) + Near(i + 1)).ThenBy(i => i))
        {
            if (total > 0 && total + texts[i].Length > MemoryLength) break;
            chosen.Add(i);
            total += texts[i].Length;
        }
        return chosen.Select(i => texts[i]).ToList();
    }

    List<Piece> Read(string source, int part)
    {
        if (!long.TryParse(source.StartsWith("tide:", StringComparison.Ordinal) ? source[5..] : source, out var id) || Open(id) is not { } memory) return [];
        var parts = new List<List<string>> { new() };
        foreach (var text in memory.Texts)
        {
            if (parts[^1].Count > 0 && parts[^1].Sum(x => x.Length) + text.Length > PartLength) parts.Add([]);
            parts[^1].Add(text);
        }
        part = Math.Clamp(part, 1, parts.Count);
        return parts[part - 1].Count == 0 ? [] :
            [memory.Piece with { Title = parts.Count == 1 ? memory.Piece.Title : $"{memory.Piece.Title} (pjesa {part} nga {parts.Count})", Texts = parts[part - 1] }];
    }

    List<Piece> ListDay(DateTime day)
    {
        var memories = store.MemoriesOn(day).Where(x => settings.MaySend(x.App) && store.Capture(x.Id) is { } capture && MaySend(capture)).ToList();
        var pieces = Time(day, day);
        if (memories.Count == 0) return pieces;
        var listed = Store.Spread(memories, Listed);
        if (listed.Count < memories.Count) pieces.Add(new($"day:{Day(day)}:{Day(day)}", "", "Kujtimet", Day(day), [$"Kjo ditë ka {memories.Count} kujtime. Këtu janë {listed.Count}, të shpërndara në gjithë ditën."]));
        pieces.AddRange(listed.Select(x => new Piece($"tide:{x.Id}", x.App, Redactor.Clean(x.Title), x.From, [$"Në ekran nga {x.From[11..16]} deri {x.To[11..16]}."])));
        return pieces;
    }

    List<Piece> Time(DateTime first, DateTime last)
    {
        var (apps, days) = store.Time(first, last);
        if (apps.Count == 0) return [];
        static string Long(long seconds) => $"{seconds / 3600} orë {seconds % 3600 / 60} min";
        var lines = apps.Where(x => settings.MaySend(x.App)).Select(x => $"{x.App}: {Long(x.Seconds)}").ToList();
        if (apps.Where(x => !settings.MaySend(x.App)).Sum(x => x.Seconds) is > 0 and var others) lines.Add($"Programe të tjera: {Long(others)}");
        var texts = new List<string> { $"Gjithsej: {Long(apps.Sum(x => x.Seconds))}", string.Join('\n', lines) };
        if (first != last) texts.AddRange(days.TakeLast(62).Select(x => $"{x.Day}: {Long(x.Seconds)}").Chunk(7).Select(week => string.Join('\n', week)));
        return [new($"day:{Day(first)}:{Day(last)}", "", "Koha e gjurmuar", first == last ? Day(first) : $"{Day(first)} deri {Day(last)}", texts)];
    }
}
