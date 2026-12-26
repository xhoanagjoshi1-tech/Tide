using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// Splits a question into the words to look for, and knows which words are forms of the same word.
static partial class Words
{
    // Words found on almost every page, in Albanian and English. They count only when a question has nothing else.
    static readonly HashSet<string> Common = new((
        "a e i u o te se ne me per dhe nga qe nje si sa ku kur cfare cila cilat cili cilin kush eshte jam je jane jemi jeni ishte ishin do kam ke ka kemi keni kane " +
        "tek pas mbi deri edhe por ose pse nuk s c ky kjo keto keta ai ajo ata ato im ime tim time yt sot une ti ta " +
        "an the of to in on for and or is are was were how what when where which who why my our your it at by from with").Split(' '));

    // Endings of Albanian nouns and adjectives, and the English plural, without accents.
    static readonly string[] Endings = (
        "a e i u s at et it ut en in un es ve ne se te ja je sh ave eve uve ive esh ash ish " +
        "jen jes jet jave jeve ia ise ine ite aja ase ane ate eja").Split(' ');

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Token();

    // Lowercase without accents, which is how the search index keeps words.
    public static string Fold(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in Whole(text).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return plain.ToString();
    }

    // Half of a character pair cannot be normalized. Encoding replaces it.
    public static string Whole(string text) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));

    // "INV-2231" stays together as "inv 2231", because its parts mean little alone.
    public static List<string> Of(string question)
    {
        var words = Fold(question).Split([' ', '\t', '\n', '\r', '\'', '’', '‘', '`'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => string.Join(' ', Token().Matches(x).Select(y => y.Value))).Where(x => x.Length > 0).Distinct().Take(24).ToList();
        var telling = words.Where(x => !Common.Contains(x)).ToList();
        return telling.Count > 0 ? telling : words;
    }

    // Two words are taken as the same one when they share a form: "Himarës" and "Himarë" share "himare".
    public static HashSet<string> Forms(string word)
    {
        var forms = new HashSet<string> { word };
        if (word.Length < 4 || !word.All(char.IsLetter)) return forms;
        foreach (var ending in Endings)
            if (word.Length - ending.Length >= 3 && word.EndsWith(ending, StringComparison.Ordinal)) forms.Add(word[..^ending.Length]);
        // "Shkodër" loses its last vowel in "Shkodra".
        if (word.EndsWith("er", StringComparison.Ordinal)) forms.Add(word[..^2] + "r");
        return forms;
    }

    // Every word that shares a form with this one. Most of them do not exist, so the archive keeps the ones it knows.
    public static IEnumerable<string> Related(string word) => word.Length < 3 || !word.All(char.IsLetter) ? [] : Forms(word)
        .SelectMany(form => Endings.Select(ending => form + ending).Append(form).Append(form[^1] == 'r' ? form[..^1] + "er" : form))
        .Distinct().Where(x => x != word);
}
