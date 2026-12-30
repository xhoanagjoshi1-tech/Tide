using System.Globalization;
using System.Text.RegularExpressions;

record Finding(long Id, string App, string Title, string At, string Text, int Captures, bool ByMeaning);

partial class Store
{
    const int Shown = 24, DaysPerWindow = 3, Considered = 60;
    // How much the words count next to the meaning, and how close a text without any of the words must be.
    // Both were chosen with 73 questions in Albanian and English whose answers were known.
    const double WordWeight = .35, CloseEnough = .3;

    // Match is what the search index looks for. Forms are the words it stands for.
    sealed record Term(string Match, List<string> Forms);

    sealed class Candidate
    {
        public required long Id; public required string App, Title, At;
        public double Words, Likeness; public long Passage;
        public double Score => Likeness + WordWeight * Words;
        public (string, string, string) Memory => (App, Title.ToUpperInvariant(), At[..10]);
    }

    // Text such as "100%" is looked for as it is written, not as a pattern.
    static string Like(string text) => "%" + Literal(text) + "%";
    static string Literal(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    // A word also stands for its other forms and, from three letters on, for longer words that start with it.
    List<Term> Terms(string question) => Words.Of(question).ConvertAll(word =>
    {
        var forms = new List<string> { word };
        var related = Words.Related(word).Where(x => !x.StartsWith(word, StringComparison.Ordinal)).ToArray();
        if (related.Length > 0)
        {
            using var r = Run($"SELECT term FROM vocabulary WHERE term IN ({string.Join(',', related.Select((_, i) => "$p" + i))})", related).ExecuteReader();
            while (r.Read()) forms.Add(r.GetString(0));
        }
        return new Term($"({string.Join(" OR ", forms.Select((x, i) => Phrase(x) + (i == 0 && x.Length > 2 ? "*" : "")))})", forms);
    });

    // How well each capture answers with its words: the share of the question it covers, where rare words weigh more.
    // The order of the search index only decides between captures that cover the same words.
    Dictionary<long, double> Covered(List<Term> terms)
    {
        var scores = new Dictionary<long, double>();
        double best = 0;
        using (var r = Run("SELECT rowid,rank FROM snapshots_search WHERE snapshots_search MATCH $p0", Any(terms)).ExecuteReader())
            while (r.Read()) { scores[r.GetInt64(0)] = r.GetDouble(1); best = Math.Min(best, r.GetDouble(1)); }
        foreach (var id in scores.Keys) scores[id] = (terms.Count == 1 ? 1 : 0) + (best < 0 ? .1 * scores[id] / best : 0);
        if (terms.Count == 1 || scores.Count == 0) return scores;

        var all = (long)Run("SELECT COUNT(*) FROM snapshots").ExecuteScalar()!;
        var found = terms.ConvertAll(term =>
        {
            var ids = new List<long>();
            using var r = Run("SELECT rowid FROM snapshots_search WHERE snapshots_search MATCH $p0", term.Match).ExecuteReader();
            while (r.Read()) ids.Add(r.GetInt64(0));
            return (Ids: ids, Weight: Math.Log(1 + (all - ids.Count + .5) / (ids.Count + .5)));
        });
        var total = found.Sum(x => x.Weight);
        foreach (var (ids, weight) in found)
            foreach (var id in ids)
                if (scores.TryGetValue(id, out var score)) scores[id] = score + weight / total;
        return scores;
    }

    static string Any(List<Term> terms) => string.Join(" OR ", terms.Select(x => x.Match));

    // The memories that best answer a question, by its words and, when the model has read it, by its meaning.
    // A window that is open every day brings at most three days, so that it does not hide the rest.
    // The words found are marked with the characters 1 and 2, which cannot be mistaken for captured text.
    // Until is the first day that no longer counts. Allowed leaves out whole programs.
    public List<Finding> Find(string question, sbyte[]? meaning = null, string since = "", int context = 30, string until = "", Func<string, bool>? allowed = null)
    {
        if (until == "") until = "9999";
        var terms = Terms(question);
        if (terms.Count == 0) return [];
        var covered = Covered(terms);
        var found = new Dictionary<(string, string, string), Candidate>();
        using (var read = Run("SELECT app,title,captured_at FROM snapshots WHERE id=$p0", 0L))
        {
            var days = new Dictionary<(string, string), int>();
            foreach (var (id, words) in covered.OrderByDescending(x => x.Value).ThenByDescending(x => x.Key))
            {
                if (found.Count == Considered) break;
                read.Parameters[0].Value = id;
                using var r = read.ExecuteReader();
                if (!r.Read() || string.CompareOrdinal(r.GetString(2), since) < 0 || string.CompareOrdinal(r.GetString(2), until) >= 0 || allowed?.Invoke(r.GetString(0)) == false) continue;
                var candidate = new Candidate { Id = id, App = r.GetString(0), Title = WindowTitle.Clean(r.GetString(1)), At = r.GetString(2), Words = words };
                var window = (candidate.App, candidate.Title.ToUpperInvariant());
                if (found.ContainsKey(candidate.Memory) || days.GetValueOrDefault(window) == DaysPerWindow) continue;
                days[window] = days.GetValueOrDefault(window) + 1;
                found[candidate.Memory] = candidate;
            }
        }
        if (meaning != null) AddByMeaning(meaning, since, until, allowed, covered, found);

        var shown = new Dictionary<(string, string), int>();
        var match = Any(terms);
        return found.Values.OrderByDescending(x => x.Score).ThenByDescending(x => x.At, StringComparer.Ordinal)
            .Where(x => (shown[(x.App, x.Title.ToUpperInvariant())] = shown.GetValueOrDefault((x.App, x.Title.ToUpperInvariant())) + 1) <= DaysPerWindow).Take(Shown)
            .Select(x => new Finding(x.Id, x.App, x.Title, x.At,
                x.Words == 0 ? PassageText(x.Id, x.Passage) : Snippet(x.Id, match, context), CapturesOf(x), x.Words == 0)).ToList();
    }

    int CapturesOf(Candidate memory)
    {
        using var r = Run("SELECT title,COUNT(*) FROM snapshots WHERE captured_at >= $p0 AND captured_at < $p1 AND app=$p2 GROUP BY title",
            memory.At[..10], NextDay(memory.At[..10]), memory.App).ExecuteReader();
        var captures = 0;
        while (r.Read()) if (WindowTitle.Clean(r.GetString(0)).Equals(memory.Title, StringComparison.OrdinalIgnoreCase)) captures += r.GetInt32(1);
        return captures;
    }

    // Empty when the capture was deleted a moment ago.
    string Snippet(long id, string match, int length) => Regex.Replace(Run("SELECT snippet(snapshots_search,2,char(1),char(2),'…',$p2) FROM snapshots_search WHERE snapshots_search MATCH $p0 AND rowid=$p1", match, id, length).ExecuteScalar() as string ?? "", @"\s+", " ");

    // The same search as text, for the command line and for Claude.
    public string Search(string question, string since = "", sbyte[]? meaning = null)
    {
        if (Words.Of(question).Count == 0) return "Shkruaj nje fjale.";
        var found = Find(question, meaning, since, context: 64);
        return found.Count == 0 ? "Asnje rezultat." : string.Join("\n\n", found.Take(20).Select(x =>
            $"ID {x.Id} | {x.At} | {Category(x.App)} | {x.App} | {x.Title}\n  {x.Text.Replace('\u0001', '[').Replace('\u0002', ']')}"));
    }

    // The words to mark on a page that shows a result: the ones asked for and their forms in the archive.
    public List<string> Forms(string question) => Terms(question).SelectMany(x => x.Forms).Distinct().ToList();
}
