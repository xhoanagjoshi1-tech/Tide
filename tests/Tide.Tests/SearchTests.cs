// Search by words: forms of Albanian words, words that say nothing, and the order of the results.
public class SearchTests
{
    static readonly DateTime Monday = new(2026, 12, 14, 9, 0, 0);

    static List<string> Titles(TestArchive archive, string question) => archive.Store.Find(question).ConvertAll(x => x.Title);

    [Theory]
    [InlineData("Si ta gjej Himarën?", "gjej,himaren")]
    [InlineData("INV-2231 për qiranë", "inv 2231,qirane")]
    [InlineData("s'ka ujë", "uje")]
    [InlineData("ku je", "ku,je")]
    [InlineData("\"*", "")]
    [InlineData("  ", "")]
    [InlineData("deti \ud83d", "deti")]
    public void Question_keeps_the_words_that_say_something(string question, string words) =>
        Assert.Equal(words, string.Join(',', Words.Of(question)));

    [Theory]
    [InlineData("himare", "himares himaren himara")]
    [InlineData("bilete", "bileta biletat biletave bileten")]
    [InlineData("shtepi", "shtepia shtepise shtepine")]
    [InlineData("qytet", "qyteti qytetit qytetin qytete qyteteve")]
    [InlineData("liber", "libri librin libra librave")]
    [InlineData("shkoder", "shkodra shkodren")]
    [InlineData("berat", "berati beratit")]
    [InlineData("qira", "qiraja qirase qirane")]
    [InlineData("mbledhje", "mbledhja mbledhjen mbledhjes mbledhjeve")]
    [InlineData("server", "servers serveri")]
    public void Forms_of_a_word_find_each_other(string word, string others)
    {
        foreach (var other in others.Split(' '))
        {
            Assert.True(Words.Forms(word).Overlaps(Words.Forms(other)), other);
            Assert.Contains(other, Words.Related(word));
            Assert.Contains(word, Words.Related(other));
        }
    }

    [Theory]
    [InlineData("deti", "detaje")]
    [InlineData("libri", "librari")]
    [InlineData("2026", "2027")]
    public void Other_words_stay_apart(string word, string other) => Assert.DoesNotContain(other, Words.Related(word));

    [Fact]
    public void Another_form_of_the_word_is_found_and_marked()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Tragetet", "Nisja për në Himarë është në orën 9");
        archive.Store.Add("chrome", "Moti", "Himalajet janë larg");

        Assert.Equal(["Tragetet"], Titles(archive, "plazhet e Himarës"));
        Assert.Contains("\u0001Himarë\u0002", archive.Store.Find("Himarës")[0].Text);
        Assert.Equal(["himares", "himare"], archive.Store.Forms("e Himarës"));
    }

    [Fact]
    public void Common_words_bring_nothing_by_themselves()
    {
        using var archive = new TestArchive();
        archive.Store.Add("word", "Kontrata", "qeraja e shtëpisë");
        archive.Store.Add("word", "Receta", "një lugë e vogël me sheqer dhe ekstrakt");

        Assert.Equal(["Kontrata"], Titles(archive, "qeraja e shtepise"));
        Assert.Equal(["Kontrata", "Receta"], Titles(archive, "e").Order());
        Assert.Empty(Titles(archive, "ek"));
    }

    [Fact]
    public void More_of_the_question_comes_first()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "word", "Të dyja", "Oferta për klientin, " + string.Join(' ', Enumerable.Repeat("shënime të tjera", 40)) + " me afat janari");
        for (var i = 0; i < 9; i++) archive.AddCapture(Monday.AddDays(i), "word", "Vetëm oferta " + i, "oferta oferta oferta");

        Assert.Equal("Të dyja", Titles(archive, "oferta në janar")[0]);
    }

    [Fact]
    public void Parts_of_a_number_or_address_stay_together()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Fatura", "Nr. INV-2231, afati 30 janar");
        archive.Store.Add("chrome", "Tjetër", "INV 77 dhe 2231 copë");
        Assert.Equal(["Fatura"], Titles(archive, "inv-2231"));
    }

    [Fact]
    public void Text_search_starts_from_the_given_day_and_counts_versions_once()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "word", "Plani", "zyxplan i vjetër");
        archive.AddCapture(Monday.AddDays(2), "word", "Plani", "zyxplan i ri");
        archive.AddCapture(Monday.AddDays(2).AddMinutes(1), "word", "Plani", "zyxplan i ri fare");

        Assert.Equal(2, archive.Store.Search("zyxplan").Split("\n\n").Length);
        var recent = archive.Store.Search("zyxplan", "2026-12-15");
        Assert.Single(recent.Split("\n\n"));
        Assert.Contains("[zyxplan] i ri", recent);
    }
}
