using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

// Search by meaning. The model is downloaded only when the person asks for it and then works on this computer alone.
static class Meaning
{
    internal sealed record Part(string Name, string Path, long Size, string Hash);

    // One fixed version, published by the authors of the model under the Apache 2.0 licence.
    const string Source = "https://huggingface.co/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2/resolve/e8f8c211226b894fcb81acc59f3b34ba3efd5f42/";
    static readonly Part[] Parts =
    [
        new(LanguageModel.Vocabulary, "sentencepiece.bpe.model", 5_069_051, "CFC8146ABE2A0488E9E2A0C56DE7952F7C11AB059ECA145A0A727AFCE0DB2865"),
        new(LanguageModel.Network, "onnx/model_quint8_avx2.onnx", 118_453_870, "98A01D88B7DE996CDEA58C32CA71208C09968D143798814B2EA09D3439DC334F")
    ];

    static readonly string Folder = Path.Combine(Store.DataDirectory, "model");
    static readonly object Gate = new();
    static readonly AutoResetEvent Changed = new(false);
    static LanguageModel? model;
    static long lastUse;
    static CancellationTokenSource? download;
    static long received;
    static string problem = "";

    // A file gets its final name only after its content was checked.
    public static bool Installed => Parts.All(x => File.Exists(Path.Combine(Folder, x.Name)));

    public static object State(Store store) => new
    {
        installed = Installed, downloading = download != null, received = Interlocked.Read(ref received), size = Parts.Sum(x => x.Size),
        unread = store.Unread, problem
    };

    // The direction of a question, or null when only its words can be used.
    public static sbyte[]? Of(string question)
    {
        if (problem != "" || string.IsNullOrWhiteSpace(question)) return null;
        try { return Read(question); }
        catch (Exception e) { Fail(e); return null; }
    }

    static sbyte[]? Read(string text)
    {
        lock (Gate)
        {
            if (!Installed) return null; // It may have been removed a moment ago.
            model ??= new LanguageModel(Folder);
            var direction = model.Read(text);
            lastUse = Environment.TickCount64;
            return direction;
        }
    }

    static void Release(long unused)
    {
        lock (Gate)
        {
            if (model == null || Environment.TickCount64 - lastUse < unused) return;
            model.Dispose();
            model = null;
        }
    }

    static void Fail(Exception e)
    {
        Console.Error.WriteLine(e);
        problem = e is DllNotFoundException or TypeInitializationException
            ? "Ky kompjuter nuk e hap dot modelin." + (OperatingSystem.IsWindows() ? " Me siguri mungon Microsoft Visual C++ Redistributable." : "")
            : "Modeli nuk u hap. Hiqe dhe shkarkoje sërish.";
    }

    public static void Install()
    {
        lock (Gate)
        {
            if (download != null || Installed) return;
            download = new CancellationTokenSource();
            problem = "";
            received = 0;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                using var client = new HttpClient();
                await Download(client, Source, Parts, Folder, download.Token);
            }
            catch (OperationCanceledException) when (download.IsCancellationRequested) { }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                problem = e is InvalidDataException ? e.Message : "Shkarkimi u ndërpre. Kontrollo internetin dhe provo përsëri.";
            }
            finally { lock (Gate) download = null; Changed.Set(); }
        });
    }

    internal static async Task Download(HttpClient client, string source, Part[] parts, string folder, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        foreach (var part in parts)
        {
            var path = Path.Combine(folder, part.Name);
            if (File.Exists(path)) { Interlocked.Add(ref received, part.Size); continue; }
            var unfinished = path + ".part";
            try
            {
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    using var answer = await client.GetAsync(source + part.Path, HttpCompletionOption.ResponseHeadersRead, stop);
                    answer.EnsureSuccessStatusCode();
                    await using var from = await answer.Content.ReadAsStreamAsync(stop);
                    await using var to = File.Create(unfinished);
                    var buffer = new byte[1 << 16];
                    var written = 0L;
                    while (await from.ReadAsync(buffer, stop).AsTask().WaitAsync(TimeSpan.FromSeconds(60), stop) is var count and > 0)
                    {
                        if ((written += count) > part.Size) break;
                        hash.AppendData(buffer, 0, count);
                        await to.WriteAsync(buffer.AsMemory(0, count), stop);
                        Interlocked.Add(ref received, count);
                    }
                    if (written != part.Size || Convert.ToHexString(hash.GetHashAndReset()) != part.Hash)
                        throw new InvalidDataException("Skedari i shkarkuar nuk është ai që pritej, prandaj u fshi. Provo përsëri.");
                }
                File.Move(unfinished, path, overwrite: true);
            }
            finally { File.Delete(unfinished); }
        }
    }

    // Also stops a download that is still running.
    public static void Remove(Store store)
    {
        lock (Gate)
        {
            download?.Cancel();
            model?.Dispose();
            model = null;
            problem = "";
            foreach (var part in Parts) File.Delete(Path.Combine(Folder, part.Name));
            store.ForgetMeaning();
        }
    }

    // Reads the archive in the background, newest captures first. It works for a quarter of the time, so the computer
    // stays free for the person. New captures wait up to five minutes, so the model does not stay in memory all day.
    public static void ReadArchive(CancellationToken stop)
    {
        var wake = new[] { stop.WaitHandle, Changed };
        using var store = new Store();
        for (var next = 0L; !stop.IsCancellationRequested;)
        {
            if (Environment.TickCount64 >= next)
            {
                try { while (Installed && problem == "" && ReadSome(store, stop)) { } }
                catch (Microsoft.Data.Sqlite.SqliteException e) { Console.Error.WriteLine(e.Message); }
                catch (Exception e) { Fail(e); }
                next = Environment.TickCount64 + 300_000;
            }
            Release(unused: 60_000);
            if (WaitHandle.WaitAny(wake, 60_000) == 1) next = 0;
        }
        Release(unused: 0);
    }

    static bool ReadSome(Store store, CancellationToken stop)
    {
        var captures = store.NextUnread(20).ConvertAll(x => (x.Id, Passages: Passages.Of(x.Title, x.Body)));
        var directions = new Dictionary<long, sbyte[]>();
        foreach (var (key, text) in captures.SelectMany(x => x.Passages).DistinctBy(x => x.Key).Where(x => !store.HasPassage(x.Key)))
        {
            var work = Stopwatch.StartNew();
            if (Read(text) is not { } direction) return false;
            directions[key] = direction;
            if (stop.WaitHandle.WaitOne(work.Elapsed * 3)) return false;
        }
        lock (Gate) if (Installed) store.SaveMeaning(captures.Select(x => (x.Id, x.Passages.Keys.AsEnumerable())), directions);
        return captures.Count > 0;
    }
}
