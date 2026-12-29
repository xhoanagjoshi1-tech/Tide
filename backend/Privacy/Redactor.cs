using System.Text;
using System.Text.RegularExpressions;

// Replaces secrets with a readable marker before text reaches the archive.
// NonBacktracking keeps matching linear, so no captured page can stall the recorder.
static class Redactor
{
    public const string Password = "[fjalëkalim i fshehur]", Key = "[çelës i fshehur]", Card = "[kartë e fshehur]",
        Iban = "[IBAN i fshehur]", PersonalNumber = "[numër personal i fshehur]";

    const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    static readonly Regex PrivateKeys = new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?(?:-----END [A-Z ]*PRIVATE KEY-----|\z)", Options | RegexOptions.Singleline);

    // Prefixes that services put on their keys. The engine limits pattern size, so one shared ending covers them all.
    static readonly Regex Tokens = new(
        @"\b(?:sk-|gh[pousr]_|github_pat_|AIza|xox[abeprs]-|glpat-|npm_|[srp]k_live_|[srp]k_test_|whsec_|pdl_|SG\.|hf_|ya29\.|GOCSPX-|eyJ)[\w.-]{16,}\w", Options);
    static readonly Regex AwsKeys = new(@"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b", Options);

    static readonly Regex UrlPasswords = new(@"://[^\s/:@]+:(?<value>[^\s/@]+)@", Options);
    static readonly Regex BearerTokens = new(@"\bbearer[ \t]+(?<value>[\w.~+/=-]{16,})", Options | RegexOptions.IgnoreCase);

    const string Value = """["']?[ \t]*[:=][ \t]*(?<value>"[^"\n]{3,}"|'[^'\n]{3,}'|[^\s"';,&]{3,})""";
    static readonly Regex PasswordFields = new(
        @"(?:password|passwd|pwd|passphrase|passcode|fjal[ëe]kalimi?|\bpin)" + Value, Options | RegexOptions.IgnoreCase);
    static readonly Regex KeyFields = new(
        @"(?:api[ _-]?key|secret|token|private[ _-]?key|access[ _-]?key)" + Value, Options | RegexOptions.IgnoreCase);

    static readonly Regex Ibans = new(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]){11,}\b", Options);
    static readonly Regex DigitRuns = new(@"\b\d(?:[ \u00A0-]?\d){12,}\b", Options);
    static readonly Regex SocialSecurity = new(@"\b\d{3}-\d{2}-\d{4}\b", Options);
    // The Albanian personal number holds the birth date: decade and year, month (women have 50 more) and day.
    // The NIPT of a business looks the same but its months start at 13, so it stays searchable.
    static readonly Regex AlbanianNumbers = new(@"\b[A-T]\d(?:0[1-9]|1[0-2]|5[1-9]|6[0-2])(?:0[1-9]|[12]\d|3[01])\d{3}[A-W]\b", Options | RegexOptions.IgnoreCase);
    // Foreign residents have 30 more in the month. The NIPT of many businesses falls there too, so a label must stand before the number.
    static readonly Regex ForeignNumbers = new(
        @"(?:\b(?:num(?:[ëe]r|ri[nt]?)|nr\.?)\s*personal|\bpersonal\s+(?:number|no\.?|id)|\bNID)[^\p{L}\p{N}]{0,10}" +
        @"(?<value>[A-T]\d(?:3[1-9]|4[0-2]|8[1-9]|9[0-2])(?:0[1-9]|[12]\d|3[01])\d{3}[A-W])\b", Options | RegexOptions.IgnoreCase);

    public static string Clean(string text)
    {
        if (text.Length == 0) return text;
        text = PrivateKeys.Replace(text, Key);
        text = Tokens.Replace(text, m => m.Value.Any(char.IsAsciiDigit) ? Key : m.Value);
        text = AwsKeys.Replace(text, Key);
        text = UrlPasswords.Replace(text, m => HideValue(m, Password));
        text = BearerTokens.Replace(text, m => HideValue(m, Key));
        text = PasswordFields.Replace(text, m => HideValue(m, Password));
        // Words such as "token" are common in ordinary text and code, so the value must also look generated.
        text = KeyFields.Replace(text, m => m.Groups["value"].Value is { Length: >= 12 } v && v.Any(char.IsAsciiDigit) ? HideValue(m, Key) : m.Value);
        text = Ibans.Replace(text, m => HideSections(m.Value, Iban, 15, 34, IsIban));
        text = DigitRuns.Replace(text, m => HideSections(m.Value, Card, 13, 19, IsCard));
        text = AlbanianNumbers.Replace(text, PersonalNumber);
        text = ForeignNumbers.Replace(text, m => HideValue(m, PersonalNumber));
        return SocialSecurity.Replace(text, PersonalNumber);
    }

    static string HideValue(Match match, string marker)
    {
        var value = match.Groups["value"];
        return value.Value.StartsWith('[') && (value.Value.StartsWith("[fjalëkalim") || value.Value.StartsWith("[çelës"))
            ? match.Value
            : match.Value[..(value.Index - match.Index)] + marker + match.Value[(value.Index - match.Index + value.Length)..];
    }

    // A card or IBAN is often followed by more characters ("4111 1111 1111 1111 123"), so every
    // section that starts and ends on a group boundary is tried, longest first.
    static string HideSections(string text, string marker, int min, int max, Func<string, bool> valid)
    {
        var positions = Enumerable.Range(0, text.Length).Where(i => char.IsAsciiLetterOrDigit(text[i])).ToArray();
        var characters = string.Concat(positions.Select(i => text[i]));
        var output = new StringBuilder();
        var copied = 0;
        for (var start = 0; start + min <= positions.Length; start++)
        {
            if (start > 0 && positions[start - 1] == positions[start] - 1) continue;
            for (var length = Math.Min(max, positions.Length - start); length >= min; length--)
            {
                var end = start + length - 1;
                if (end + 1 < positions.Length && positions[end + 1] == positions[end] + 1) continue;
                if (!valid(characters.Substring(start, length))) continue;
                output.Append(text, copied, positions[start] - copied).Append(marker);
                copied = positions[end] + 1;
                start = end;
                break;
            }
        }
        return output.Append(text, copied, text.Length - copied).ToString();
    }

    static bool IsCard(string digits)
    {
        int Prefix(int length) => int.Parse(digits[..length]);
        var known = digits.Length switch
        {
            14 => Prefix(2) is 36 or 38 or 39 || Prefix(3) is >= 300 and <= 305,
            15 => Prefix(2) is 34 or 37,
            16 => digits[0] == '4' || Prefix(2) is >= 50 and <= 69 || Prefix(4) is >= 2221 and <= 2720 or >= 3528 and <= 3589,
            13 or 19 => digits[0] == '4' || Prefix(2) is 62,
            _ => false
        };
        if (!known) return false;
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[^(i + 1)] - '0';
            if (i % 2 == 1 && (digit *= 2) > 9) digit -= 9;
            sum += digit;
        }
        return sum % 10 == 0;
    }

    static bool IsIban(string value)
    {
        if (!char.IsAsciiLetter(value[0]) || !char.IsAsciiLetter(value[1]) || !char.IsAsciiDigit(value[2]) || !char.IsAsciiDigit(value[3])) return false;
        // The first four characters count last, and letters count as 10 to 35.
        var remainder = 0;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[(i + 4) % value.Length];
            remainder = char.IsAsciiDigit(c) ? (remainder * 10 + c - '0') % 97 : (remainder * 100 + c - 'A' + 10) % 97;
        }
        return remainder == 1;
    }
}
