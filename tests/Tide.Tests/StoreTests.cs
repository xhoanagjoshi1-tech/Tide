public class StoreTests
{
    static readonly DateTime Morning = new(2026, 12, 20, 8, 0, 0);

    [Fact]
    public void Summary_counts_every_capture_and_reaches_the_end_of_the_day()
    {
        using var archive = new TestArchive();
        for (var i = 0; i < 250; i++) archive.AddCapture(Morning.AddMinutes(i), i < 200 ? "code" : "chrome", $"Dritarja {i}", "tekst");

        var summary = archive.Store.Summarize("day", "2026-12-20");

        Assert.Contains("Kapje: 250", summary);
        Assert.Contains("code (200), chrome (50)", summary);
        Assert.Contains("Dritarja 0.", summary);
        Assert.Contains("Dritarja 249.", summary);
        Assert.Contains("Shfaqen 100 kapje", summary);
        Assert.Equal(100, summary.Split('\n').Count(line => line.Contains("Dritarja ")));
    }

    [Fact]
    public void Short_summary_lists_everything_without_a_note()
    {
        using var archive = new TestArchive();
        for (var i = 0; i < 3; i++) archive.AddCapture(Morning.AddMinutes(i), "code", $"Dritarja {i}", "tekst");

        var summary = archive.Store.Summarize("week", "2026-W51");

        Assert.Contains("Kapje: 3", summary);
        Assert.DoesNotContain("Shfaqen", summary);
        Assert.Equal(3, summary.Split('\n').Count(line => line.Contains("Dritarja ")));
    }

    [Fact]
    public void Entity_is_found_by_its_exact_name()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Morning, "code", "Plani", "Punë për Tide-Cloud sot");
        archive.Store.SaveEntity("Tide-Cloud", "project", "Portali");

        Assert.Contains("Punë për Tide-Cloud", archive.Store.Entity("tide-cloud"));
        Assert.DoesNotContain("Punë për Tide-Cloud", archive.Store.Entity("%"));
    }

    [Fact]
    public void Time_stays_with_the_app_that_was_used()
    {
        using var archive = new TestArchive();
        archive.Store.TrackActivity("code", 1);
        Thread.Sleep(1100);
        archive.Store.TrackActivity("code", 1);
        Thread.Sleep(1100);
        archive.Store.TrackActivity("chrome", 1);

        var totals = archive.SecondsByApp();
        Assert.True(totals["code"] >= 2, $"code: {totals["code"]}");
        Assert.True(totals["chrome"] >= 1);
    }

    [Fact]
    public void Search_ignores_accents()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Oferta", "Çelësi i shtëpisë");
        Assert.Contains("Oferta", archive.Store.Search("celesi"));
    }
}
