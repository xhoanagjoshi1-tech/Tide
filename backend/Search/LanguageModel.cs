using System.IO;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

// A small language model that runs on this computer. It turns text into a direction of 384 numbers,
// and texts that mean similar things point in similar directions, even in different languages.
sealed class LanguageModel : IDisposable
{
    public const string Network = "model_quint8_avx2.onnx", Vocabulary = "sentencepiece.bpe.model";
    // Every direction is stored in whole numbers with this length. No single number of a real one goes above 127.
    internal const int Length = 200;
    const int LongestText = 128;

    readonly InferenceSession session;
    readonly Tokens tokens;

    public LanguageModel(string folder)
    {
        // On Windows, ONNX Runtime tells the system how it is used, and the system may pass that on to Microsoft.
        OrtEnv.Instance().DisableTelemetryEvents();
        tokens = new Tokens(File.ReadAllBytes(Path.Combine(folder, Vocabulary)));
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1, EnableCpuMemArena = false, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        // Threads that wait for work must not keep the processor busy.
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        session = new InferenceSession(Path.Combine(folder, Network), options);
    }

    public sbyte[] Read(string text)
    {
        var ids = tokens.Of(text, LongestText);
        int[] shape = [1, ids.Length];
        using var output = session.Run([
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, ids.Length).ToArray(), shape)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[ids.Length], shape))
        ]);
        // The meaning of the text is the average of the meaning of its tokens.
        var values = output[0].AsTensor<float>().ToArray();
        var direction = new double[values.Length / ids.Length];
        for (var i = 0; i < values.Length; i++) direction[i % direction.Length] += values[i];
        var length = Math.Sqrt(direction.Sum(x => x * x));
        return Array.ConvertAll(direction, x => (sbyte)Math.Clamp(Math.Round(x / length * Length), -127, 127));
    }

    public void Dispose() => session.Dispose();
}

// Splits text into the pieces the model knows, choosing the most likely way to write each word with them.
sealed class Tokens
{
    const char Space = '\u2581';
    const int Start = 0, End = 2, Unknown = 3;

    readonly Dictionary<ulong, (int Id, float Score)> pieces = new(250_000);
    readonly int longest;
    readonly float unknownScore;

    // The file is a list of pieces in protobuf form. Pieces are found by a hash of their characters, which takes
    // a quarter of the memory of keeping them as text.
    public Tokens(ReadOnlySpan<byte> file)
    {
        var lowest = 0f;
        // The model has one more special piece at the start than the file.
        for (var id = 1; file.Length > 0 && file[0] == 0x0A; id++)
        {
            file = file[1..];
            var piece = file[..Number(ref file)];
            file = file[piece.Length..];
            var text = ""; var score = 0f; var ordinary = true;
            while (piece.Length > 0)
            {
                var field = piece[0];
                piece = piece[1..];
                if (field == 0x0A) { var size = Number(ref piece); text = Encoding.UTF8.GetString(piece[..size]); piece = piece[size..]; }
                else if (field == 0x15) { score = BitConverter.ToSingle(piece); piece = piece[4..]; }
                else if (field == 0x18) ordinary = Number(ref piece) == 1;
                else throw new InvalidDataException("Skedari i modelit nuk kuptohet.");
            }
            if (!ordinary) continue;
            pieces.Add(text.Aggregate(HashStart, Hash), (id, score));
            longest = Math.Max(longest, text.Length);
            lowest = Math.Min(lowest, score);
        }
        unknownScore = lowest - 10;
    }

    static int Number(ref ReadOnlySpan<byte> bytes)
    {
        var value = 0;
        for (var shift = 0; ; shift += 7)
        {
            var part = bytes[0];
            bytes = bytes[1..];
            value |= (part & 127) << shift;
            if (part < 128) return value;
        }
    }

    const ulong HashStart = 14695981039346656037;
    static ulong Hash(ulong hash, char c) => (hash ^ c) * 1099511628211;

    public long[] Of(string text, int most)
    {
        var ids = new List<long> { Start };
        foreach (var word in Plain(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (ids.Count >= most) break;
            ids.AddRange(Split(Space + word[..Math.Min(word.Length, 1000)]));
        }
        return [.. ids.Take(most - 1), End];
    }

    static string Plain(string text)
    {
        var whole = Words.Whole(text).Normalize(NormalizationForm.FormKC);
        // Invisible marks separate words, except the one that only allows a word to break at the end of a line.
        return string.Concat(whole.Select(c => c is >= '\u200B' and <= '\u200F' or '\uFEFF' ? " " : c == '\u00AD' || char.IsControl(c) && !char.IsWhiteSpace(c) ? "" : c.ToString()));
    }

    List<long> Split(string word)
    {
        var best = new (double Score, int From, int Id)[word.Length + 1];
        Array.Fill(best, (double.NegativeInfinity, 0, 0), 1, word.Length);
        void Reach(int end, double score, int from, int id) { if (score > best[end].Score) best[end] = (score, from, id); }
        for (var from = 0; from < word.Length; from++)
        {
            if (double.IsNegativeInfinity(best[from].Score)) continue; // The middle of a character pair.
            var one = char.IsHighSurrogate(word[from]) && from + 1 < word.Length ? 2 : 1;
            var (hash, known) = (HashStart, false);
            for (var end = from + 1; end <= word.Length && end - from <= longest; end++)
            {
                hash = Hash(hash, word[end - 1]);
                if (!pieces.TryGetValue(hash, out var piece)) continue;
                Reach(end, best[from].Score + piece.Score, from, piece.Id);
                known |= end - from == one;
            }
            if (!known) Reach(from + one, best[from].Score + unknownScore, from, Unknown);
        }
        var ids = new List<long>();
        for (var end = word.Length; end > 0; end = best[end].From)
            if (best[end].Id != Unknown || ids.Count == 0 || ids[^1] != Unknown) ids.Add(best[end].Id); // Unknown pieces in a row are one.
        ids.Reverse();
        return ids;
    }
}
