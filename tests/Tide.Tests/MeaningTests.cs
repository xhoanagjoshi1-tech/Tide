using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

// Search by meaning, with made-up directions in place of the model.
public class MeaningTests
{
    static readonly DateTime Monday = new(2026, 12, 14, 9, 0, 0);
    const string Ferry = "Anija niset çdo mëngjes nga porti dhe biletat blihen në sportel, një orë para nisjes";
    const string Bread = "Mielli, uji dhe majaja përzihen dhe brumi lihet të pushojë gjithë natën në frigorifer";

    // Points along one of the 384 axes, or between two of them.
    static sbyte[] Toward(int axis, int other = -1)
    {
        var direction = new sbyte[384];
        direction[axis] = (sbyte)(other < 0 ? 127 : 100);
        if (other >= 0) direction[other] = 77;
        return direction;
    }

    // Reads everything that is unread: a passage points along the axis of the first text it contains.
    static void Read(TestArchive archive, params string[] texts)
    {
        var captures = archive.Store.NextUnread(1000).ConvertAll(x => (x.Id, Passages: Passages.Of(x.Title, x.Body)));
        var directions = captures.SelectMany(x => x.Passages).DistinctBy(x => x.Key)
            .ToDictionary(x => x.Key, x => Toward(Array.FindIndex(texts, y => x.Value.Contains(y)) is var i && i >= 0 ? i : 300));
        archive.Store.SaveMeaning(captures.Select(x => (x.Id, x.Passages.Keys.AsEnumerable())), directions);
    }

    [Fact]
    public void Text_without_the_words_is_found_by_its_meaning()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Porti", "Kreu\nKontakt\n" + Ferry + "\n12:31");
        archive.Store.Add("chrome", "Furra", Bread);
        Assert.Empty(archive.Store.Find("udhëtim me traget"));

        Read(archive, Ferry, Bread);
        var found = Assert.Single(archive.Store.Find("udhëtim me traget", Toward(0)));
        Assert.Equal(("Porti", 1, true), (found.Title, found.Captures, found.ByMeaning));
        Assert.Contains("Anija niset çdo mëngjes", found.Text);
        Assert.Contains("Porti", archive.Store.Search("udhëtim me traget", meaning: Toward(0)));
        Assert.Equal("Asnje rezultat.", archive.Store.Search("udhëtim me traget", DateTime.Today.AddDays(1).ToString("yyyy-MM-dd"), Toward(0)));
        Assert.Empty(archive.Store.Find("udhëtim me traget", Toward(200)));
    }

    [Fact]
    public void Words_and_meaning_together_come_first()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Vetëm kuptimi", Ferry);
        archive.Store.Add("chrome", "Vetëm fjala", "brumi i trageteve është fjalë pa lidhje këtu fare");
        archive.Store.Add("chrome", "Të dyja", Ferry + " me tragetin e madh");
        Read(archive, Ferry, "pa lidhje");
        Assert.Equal([("Të dyja", false), ("Vetëm kuptimi", true), ("Vetëm fjala", false)], archive.Store.Find("traget", Toward(0)).Select(x => (x.Title, x.ByMeaning)));
        Assert.Equal(["Të dyja", "Vetëm fjala"], archive.Store.Find("traget").Select(x => x.Title).Order());
    }

    [Fact]
    public void What_the_model_read_is_deleted_with_the_text()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "chrome", "Porti", Ferry);
        archive.AddCapture(Monday.AddDays(1), "chrome", "Porti", Ferry + "\n" + Bread + ". " + Bread + ". " + Bread);
        archive.AddCapture(Monday.AddDays(2), "chrome", "Furra", Bread);
        Read(archive, Ferry, Bread);
        archive.AddCapture(Monday.AddDays(1), "chrome", "Ende pa lexuar", "tekst tjetër fare");
        long Lost() => archive.Count("snapshot_passages WHERE snapshot_id NOT IN (SELECT id FROM snapshots)") + archive.Count("unread WHERE snapshot_id NOT IN (SELECT id FROM snapshots)")
            + archive.Count("passages WHERE id NOT IN (SELECT passage_id FROM snapshot_passages)");

        archive.Store.DeletePeriod(Monday.AddDays(1), Monday.AddDays(1));
        Assert.Equal(0, Lost());
        Assert.Equal(0, archive.Store.Unread);
        Assert.Equal(["Porti"], archive.Store.Find("udhëtim", Toward(0)).Select(x => x.Title));

        archive.Store.DeleteMemory(1);
        Assert.Empty(archive.Store.Find("udhëtim", Toward(0)));
        Assert.Equal(["Furra"], archive.Store.Find("gatim", Toward(1)).Select(x => x.Title));
        archive.Store.Wipe();
        Assert.Equal(0, archive.Count("passages") + archive.Count("snapshot_passages") + archive.Count("unread"));
    }

    [Fact]
    public void A_capture_deleted_while_it_is_read_does_not_come_back()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "chrome", "Porti", Ferry);
        var captures = archive.Store.NextUnread(10).ConvertAll(x => (x.Id, Passages: Passages.Of(x.Title, x.Body)));
        archive.Store.DeleteMemory(1);
        archive.Store.SaveMeaning(captures.Select(x => (x.Id, x.Passages.Keys.AsEnumerable())), captures[0].Passages.ToDictionary(x => x.Key, _ => Toward(0)));
        Assert.Equal(0, archive.Count("passages") + archive.Count("snapshot_passages"));
    }

    [Fact]
    public void Without_the_model_everything_waits_to_be_read_again()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Porti", Ferry);
        archive.Store.Add("chrome", "Furra", Bread);
        Read(archive, Ferry, Bread);
        Assert.Equal(0, archive.Store.Unread);
        archive.Store.ForgetMeaning();
        Assert.Equal((2, 0), (archive.Store.Unread, archive.Count("passages")));
        Assert.Equal(["Furra", "Porti"], archive.Store.NextUnread(5).Select(x => x.Title));
    }

    [Fact]
    public void An_archive_from_before_the_model_waits_to_be_read()
    {
        var directory = Directory.CreateTempSubdirectory("tide-old-").FullName;
        using (var archive = new TestArchive(directory, keep: true))
        {
            archive.Store.Add("chrome", "Porti", Ferry);
            archive.Execute("DROP TRIGGER snapshots_unread; DROP TRIGGER snapshots_forgotten; DROP TABLE vocabulary; DROP TABLE passages; DROP TABLE snapshot_passages; DROP TABLE unread; PRAGMA user_version=2;");
        }
        SqliteConnection.ClearAllPools();
        using var upgraded = new TestArchive(directory);
        Assert.Equal(1, upgraded.Store.Unread);
        Assert.Equal(["Porti"], upgraded.Store.Find("sportele").Select(x => x.Title));
    }

    [Fact]
    public void A_small_change_on_a_page_leaves_the_other_passages_as_they_were()
    {
        var lines = Enumerable.Range(0, 60).Select(i => $"Rreshti {(char)('a' + i % 26)}{(char)('a' + i / 26)} me tekst të zakonshëm për provë").ToList();
        var before = Passages.Of("Faqja", string.Join('\n', lines));
        lines.Insert(3, "Një rresht i ri që u shkrua tani");
        var after = Passages.Of("Faqja", string.Join('\n', lines));
        Assert.InRange(after.Keys.Except(before.Keys).Count(), 1, 3);
        Assert.True(before.Count > 6);
        Assert.All(before.Values, x => Assert.InRange(x.Length, 1, 300));
    }

    [Fact]
    public void Passages_keep_all_the_text_and_ignore_clocks()
    {
        static string Letters(IEnumerable<string> texts) => string.Concat(string.Concat(texts).Where(x => !char.IsWhiteSpace(x)));
        var sentences = Enumerable.Range(0, 20).Select(i => $"Fjalia {(char)('a' + i)} është mjaft e gjatë dhe tregon diçka për udhëtimin. ").ToList();
        var body = string.Concat(sentences) + "\n" + string.Join(' ', Enumerable.Range(0, 90).Select(i => "fjalë" + (char)('a' + i % 26) + (char)('a' + i / 26)));
        Assert.Equal(Letters([body]), Letters(Passages.Of("", body).Values));
        // A character that takes two places is never cut in half.
        var joined = Passages.Of("", "dy fjalë " + new string('x', 290) + "😀" + new string('y', 400)).Values.First();
        Assert.Equal(299, joined.Length);
        Assert.Equal(Passages.Of("", "Ora është 12:31 tani").Keys, Passages.Of("", "Ora është 9:05 tani").Keys);
        Assert.Empty(Passages.Of("Slack", "OK\n12:31\n✓"));
        Assert.Empty(Passages.Of("(3) Kutia hyrëse - Google Chrome", ""));
        Assert.Equal(["Biletat për në Himarë"], Passages.Of("(3) Biletat për në Himarë - Google Chrome", "").Values);
    }

    [Fact]
    public void Likeness_is_the_angle_between_directions()
    {
        static sbyte[] Point(params (int Axis, double Value)[] values)
        {
            var direction = new sbyte[384];
            foreach (var (axis, value) in values) direction[axis] = (sbyte)Math.Round(value * LanguageModel.Length);
            return direction;
        }
        var side = Math.Sqrt(.25);
        var a = Point((0, side), (1, side), (2, side), (383, side));
        Assert.Equal(1, Store.Likeness(a, a), 2);
        Assert.Equal(.5, Store.Likeness(a, Point((0, side), (1, side), (7, side), (8, side))), 2);
        Assert.Equal(0, Store.Likeness(a, Point((9, side))), 2);
        Assert.Equal(-1, Store.Likeness(a, Array.ConvertAll(a, x => (sbyte)-x)), 2);
    }

    // A vocabulary file with a few pieces. The first three are special, as in the real one.
    static byte[] Vocabulary(params (string Text, float Score)[] pieces)
    {
        var file = new List<byte>();
        foreach (var (text, score, kind) in pieces.Select(x => (x.Text, x.Score, 1)).Prepend(("</s>", 0f, 3)).Prepend(("<s>", 0f, 3)).Prepend(("<unk>", 0f, 2)))
        {
            var name = Encoding.UTF8.GetBytes(text);
            byte[] piece = [0x0A, (byte)name.Length, .. name, 0x15, .. BitConverter.GetBytes(score), .. kind == 1 ? Array.Empty<byte>() : [0x18, (byte)kind]];
            file.AddRange([0x0A, (byte)piece.Length, .. piece]);
        }
        return [.. file, 0x12, 0];
    }

    [Fact]
    public void Text_is_split_into_the_most_likely_pieces()
    {
        var tokens = new Tokens(Vocabulary(("▁", -5), ("▁bi", -4), ("leta", -4), ("▁bileta", -9), ("t", -3), ("b", -6), ("i", -6), ("a", -6)));
        const int Space = 4, Bi = 5, Leta = 6, T = 8, B = 9;
        Assert.Equal([0, Bi, Leta, T, 2], tokens.Of("biletat", 20));
        Assert.Equal([0, Bi, Leta, 2], tokens.Of("  bileta\n", 20));
        Assert.Equal([0, Space, 3, B, 3, 2], tokens.Of("zzb😀", 20));
        Assert.Equal([0, 2], tokens.Of("", 20));
        Assert.Equal([0, Bi, Leta, 2], tokens.Of("bileta bileta bileta", 4));
        Assert.Equal([0, Space, 3, 2], tokens.Of("\ud83d", 20));
    }

    sealed class Server(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked.Add(request.RequestUri!.AbsolutePath);
            Assert.Empty(request.Headers);
            return Task.FromResult(files.TryGetValue(request.RequestUri.AbsolutePath, out var file)
                ? new HttpResponseMessage { Content = new ByteArrayContent(file) } : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task Only_the_expected_files_are_kept_from_a_download()
    {
        var folder = Path.Combine(Directory.CreateTempSubdirectory("tide-model-").FullName, "model");
        byte[] good = [1, 2, 3], other = [1, 2, 4], longer = [1, 2, 3, 4];
        Meaning.Part[] parts = [new("fjalori", "a", 3, Convert.ToHexString(SHA256.HashData(good))), new("modeli", "b", 3, Convert.ToHexString(SHA256.HashData(good)))];
        Task Download(Server server) => Meaning.Download(new HttpClient(server), "https://model.example/", parts, folder, default);

        foreach (var bad in new[] { other, longer, [] })
            await Assert.ThrowsAsync<InvalidDataException>(() => Download(new Server(new() { ["/a"] = good, ["/b"] = bad })));
        await Assert.ThrowsAsync<HttpRequestException>(() => Download(new Server(new() { ["/a"] = good })));
        Assert.Equal(["fjalori"], Directory.GetFiles(folder).Select(Path.GetFileName));

        var last = new Server(new() { ["/a"] = good, ["/b"] = good });
        await Download(last);
        Assert.Equal(["/b"], last.Asked);
        Assert.Equal(good, File.ReadAllBytes(Path.Combine(folder, "modeli")));
        Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
    }
}
