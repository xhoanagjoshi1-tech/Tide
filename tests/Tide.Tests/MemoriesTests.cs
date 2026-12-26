// Grouping captures into memories, topics, search, time and deleting one memory.
public class MemoriesTests
{
    static readonly DateTime Monday = new(2026, 12, 14, 9, 0, 0);

    static List<Memory> On(TestArchive archive, DateTime day, string topic = "") => archive.Store.MemoryDays(day, 1, topic).Days.SelectMany(x => x.Memories).ToList();

    [Theory]
    [InlineData("(3) Kutia hyrëse - Google Chrome", "Kutia hyrëse")]
    [InlineData("● Program.cs - Tide - Visual Studio Code", "Program.cs - Tide")]
    [InlineData("Lajme and 12 more pages - Personal - Microsoft\u200b Edge", "Lajme")]
    [InlineData("Lajme - Microsoft Edge", "Lajme")]
    [InlineData("Plani 2027 - Word", "Plani 2027")]
    [InlineData("Google Chrome", "Google Chrome")]
    [InlineData("(5)", "(5)")]
    public void Title_is_what_the_person_would_call_it(string title, string expected) => Assert.Equal(expected, WindowTitle.Clean(title));

    [Fact]
    public void Captures_of_the_same_window_are_one_memory_per_day()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "chrome", "Kutia hyrëse - Google Chrome", "një");
        archive.AddCapture(Monday.AddMinutes(5), "code", "Kutia hyrëse", "program tjetër");
        archive.AddCapture(Monday.AddHours(2), "chrome", "(2) Kutia hyrëse - Google Chrome", "dy", lastSeen: Monday.AddHours(3));
        archive.AddCapture(Monday.AddDays(1), "chrome", "Kutia hyrëse - Google Chrome", "tre");

        var memories = On(archive, Monday);
        Assert.Equal(["chrome", "code"], memories.Select(x => x.App));
        Assert.Equal((2, "2026-12-14 09:00:00", "2026-12-14 12:00:00", 3L), (memories[0].Captures, memories[0].From, memories[0].To, memories[0].Id));
    }

    [Fact]
    public void Text_seen_again_later_does_not_stretch_the_first_day()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "code", "Plani", "teksti", lastSeen: Monday.AddDays(3));
        Assert.Equal("2026-12-14 09:00:00", Assert.Single(On(archive, Monday)).To);
    }

    [Fact]
    public void Days_are_read_in_steps_and_empty_days_are_skipped()
    {
        using var archive = new TestArchive();
        foreach (var back in new[] { 0, 1, 40 }) archive.AddCapture(Monday.AddDays(-back), "code", "Puna", "teksti " + back);

        var (first, older) = archive.Store.MemoryDays(Monday, 2);
        Assert.Equal(["2026-12-14", "2026-12-13"], first.Select(x => x.Day));
        Assert.True(older);
        var (rest, more) = archive.Store.MemoryDays(new DateTime(2026, 12, 12), 2);
        Assert.Equal(["2026-11-04"], rest.Select(x => x.Day));
        Assert.False(more);
    }

    [Fact]
    public void Topic_keeps_only_captures_that_mention_it()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "chrome", "Moti", "Në Himarë dielli del herët");
        archive.AddCapture(Monday.AddHours(1), "chrome", "Lajme", "asgjë nga deti");
        archive.AddCapture(Monday.AddDays(-9), "slack", "Biseda", "shkojmë në HIMARE nesër");
        archive.Store.SaveEntity("Himarë", "topic", "Udhëtimi i verës");
        archive.Store.SaveEntity("Lajme", "topic", "");

        Assert.Equal(["Moti", "Biseda"], archive.Store.MemoryDays(Monday, 5, "Himarë").Days.SelectMany(x => x.Memories).Select(x => x.Title));
        Assert.Empty(archive.Store.MemoryDays(Monday, 5, "\" OR *").Days);
        var topic = Assert.Single(archive.Store.Topics());
        Assert.Equal(("Himarë", 2L), (topic.Name, topic.SnapshotCount));
        Assert.True(archive.Store.DeleteTopic("Himarë"));
        Assert.Empty(archive.Store.Topics());
        Assert.Equal(3, archive.Count("snapshots"));
    }

    [Fact]
    public void Open_memory_knows_its_moments_and_neighbours()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "word", "E para", "a");
        archive.AddCapture(Monday.AddHours(1), "code", "E dyta", "b1");
        archive.AddCapture(Monday.AddHours(2), "code", "E dyta", "b2");
        archive.AddCapture(Monday.AddHours(3), "word", "E treta", "c");

        var memory = archive.Store.OpenMemory(2)!;
        Assert.Equal(("b1", "E para", "E treta"), (memory.Body, memory.Previous!.Title, memory.Next!.Title));
        Assert.Equal([2L, 3L], memory.Moments.Select(x => x.Id));
        Assert.Null(archive.Store.OpenMemory(1)!.Previous);
        Assert.Null(archive.Store.OpenMemory(99));
    }

    [Fact]
    public void Neighbours_are_what_was_on_the_screen_around_the_opened_moment()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "word", "Plani", "a");
        archive.AddCapture(Monday.AddHours(1), "code", "Kodi", "b");
        archive.AddCapture(Monday.AddHours(2), "word", "Plani", "c");
        archive.AddCapture(Monday.AddHours(3), "word", "Plani", "d");
        archive.AddCapture(Monday.AddHours(4), "slack", "Biseda", "e");

        Assert.Equal((null, 2L), (archive.Store.OpenMemory(1)!.Previous?.Id, archive.Store.OpenMemory(1)!.Next!.Id));
        Assert.Equal((2L, 5L), (archive.Store.OpenMemory(4)!.Previous!.Id, archive.Store.OpenMemory(4)!.Next!.Id));
    }

    [Fact]
    public void Deleting_a_memory_removes_all_its_text_and_nothing_else()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "code", "Sekreti", "zyxone");
        archive.AddCapture(Monday.AddHours(1), "code", "Sekreti", "zyxtwo");
        archive.AddCapture(Monday.AddDays(1), "code", "Sekreti", "zyxtomorrow");
        archive.AddCapture(Monday, "word", "Sekreti", "zyxword");
        archive.Store.TrackActivity("code", 5);
        archive.Store.Summarize("day", "2026-12-14");

        Assert.Equal(2, archive.Store.DeleteMemory(1));

        Assert.Equal(0, archive.Store.DeleteMemory(1));
        Assert.DoesNotContain("zyxone", archive.Bytes());
        Assert.DoesNotContain("zyxtwo", archive.Bytes());
        Assert.Equal(2, archive.Count("snapshots"));
        Assert.Equal(5, archive.SecondsByApp()["code"]);
        Assert.Equal(0, archive.Count("summaries"));
    }

    [Fact]
    public void Find_groups_versions_and_marks_the_words()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "chrome", "Plazhet - Google Chrome", "Plazhi i Gjipesë është larg");
        archive.AddCapture(Monday.AddMinutes(1), "chrome", "Plazhet - Google Chrome", "Plazhi i Gjipesë është larg shumë");
        archive.AddCapture(Monday, "word", "Shënime", "nga plazhi");

        var found = archive.Store.Find("plazhi");
        Assert.Equal([("Plazhet", 2), ("Shënime", 1)], found.Select(x => (x.Title, x.Captures)).Order());
        Assert.Contains("\u0001Plazhi\u0002", found.Single(x => x.App == "chrome").Text);
        Assert.Single(archive.Store.Find("gjipese"));
        Assert.Empty(archive.Store.Find("  "));
        Assert.Empty(archive.Store.Find("\"*"));
    }

    [Fact]
    public void A_window_open_all_day_does_not_hide_the_other_findings()
    {
        using var archive = new TestArchive();
        for (var i = 0; i < 330; i++) archive.AddCapture(Monday.AddMinutes(i), "chrome", $"({i}) Kutia hyrëse - Google Chrome", "plazhi " + i);
        for (var back = 1; back < 9; back++) archive.AddCapture(Monday.AddDays(-back), "chrome", "Kutia hyrëse - Google Chrome", "plazhi dje " + back);
        archive.AddCapture(Monday.AddDays(-30), "word", "Shënime", "rreth " + string.Join(' ', Enumerable.Repeat("fjalë", 60)) + " plazhi i vogël");

        var found = archive.Store.Find("plazhi");
        Assert.Equal(["chrome", "chrome", "chrome", "word"], found.Select(x => x.App).Order());
        Assert.Equal(3, found.Where(x => x.App == "chrome").Select(x => x.At[..10]).Distinct().Count());
    }

    [Fact]
    public void Time_is_split_by_app_and_day()
    {
        using var archive = new TestArchive();
        archive.Store.TrackActivity("code", 5);
        var (apps, days) = archive.Store.Time(DateTime.Today, DateTime.Today);
        Assert.Equal([new AppTime("code", 5)], apps);
        Assert.Equal([new DayTime(DateTime.Today.ToString("yyyy-MM-dd"), 5)], days);
        Assert.Empty(archive.Store.Time(DateTime.Today.AddDays(-3), DateTime.Today.AddDays(-1)).Apps);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(30, 1)]
    [InlineData(365, 0)]
    public void Shorter_retention_says_what_it_will_delete(int days, int expected)
    {
        using var archive = new TestArchive();
        archive.AddCapture(DateTime.Today.AddDays(-40), "code", "I vjetër", "a");
        archive.AddCapture(DateTime.Today.AddDays(-40), "code", "Ende në përdorim", "b", lastSeen: DateTime.Today.AddDays(-2));
        Assert.Equal(expected, archive.Store.CountOlder(days));
        Assert.Equal(expected, archive.Store.ApplyRetention(days));
    }
}
