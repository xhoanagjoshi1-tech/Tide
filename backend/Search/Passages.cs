using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Splits captured text into passages short enough for the model.
static partial class Passages
{
    const int Shortest = 100, Longest = 300;

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"\p{L}{3,}")]
    private static partial Regex Word();

    // Two captures of one page differ in a few lines. The text of a line decides where a passage ends, so a change
    // moves only the passages around it, and the rest are recognised and not read again.
    public static Dictionary<long, string> Of(string title, string body)
    {
        var passages = new Dictionary<long, string>();
        void Keep(string text, int words = 2) { if (Word().Matches(text).Count >= words) passages.TryAdd(Key(text), text); }
        // A title of two words, such as "Kutia hyrëse", says too little and would come up for unrelated questions.
        Keep(WindowTitle.Clean(title), words: 3);
        foreach (var passage in Cut(body)) Keep(passage);
        return passages;
    }

    // The whole text in order, with nothing left out.
    public static List<string> Cut(string body)
    {
        var passages = new List<string>();
        var current = new StringBuilder();
        void Close() { if (current.Length > 0) passages.Add(current.ToString()); current.Clear(); }
        foreach (var line in body.Split('\n').SelectMany(Pieces))
        {
            if (current.Length + line.Length > Longest) Close();
            if (current.Length > 0) current.Append('\n');
            current.Append(line);
            if (current.Length >= Shortest && Key(line) % 3 == 0) Close();
        }
        Close();
        return passages;
    }

    // A long paragraph is split after a sentence, or between words when a sentence is too long as well.
    static IEnumerable<string> Pieces(string line)
    {
        line = line.Trim();
        while (line.Length > Longest)
        {
            var end = line.LastIndexOfAny(['.', '!', '?', ';'], Longest - 1, Longest - Shortest) + 1;
            if (end == 0) end = line.LastIndexOf(' ', Longest - 1, Longest - Shortest) + 1;
            if (end == 0) end = char.IsHighSurrogate(line[Longest - 1]) ? Longest - 1 : Longest;
            yield return line[..end].Trim();
            line = line[end..].Trim();
        }
        if (line.Length > 0) yield return line;
    }

    // A clock or a counter on the page does not make a new passage.
    static long Key(string text) => BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(Number().Replace(text, "0")))) & long.MaxValue;
}
