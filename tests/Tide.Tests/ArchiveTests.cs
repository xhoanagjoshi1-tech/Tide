using System.Text;
using Microsoft.Data.Sqlite;

// Masking on save, upgrades from earlier databases, and deletion.
public class ArchiveTests
{
    static readonly DateTime Monday = new(2026, 12, 14, 9, 0, 0);

    [Fact]
    public void Secrets_never_reach_the_file()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Password: titullSekret", "Karta 4111 1111 1111 1111 për pagesën", "https://example.com/a");
        Assert.Contains(Redactor.Card, archive.Store.Open("1"));
        Assert.DoesNotContain("titullSekret", archive.Bytes());
        Assert.DoesNotContain("4111 1111", archive.Bytes());
    }

    [Fact]
    public void Page_address_is_stored_and_searchable()
    {
        using var archive = new TestArchive();
        archive.Store.Add("chrome", "Artikull", "tekst", "https://detiadriatik.example/plazhi");
        Assert.Contains("Artikull", archive.Store.Search("detiadriatik"));
        Assert.Contains("\nhttps://detiadriatik.example/plazhi\n\ntekst", archive.Store.Open("1"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Earlier_database_keeps_every_capture_once(int version)
    {
        var directory = Directory.CreateTempSubdirectory("tide-old-").FullName;
        using (var db = new SqliteConnection($"Data Source={Path.Combine(directory, "tide.db")};Pooling=False"))
        {
            db.Open();
            void Sql(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
            Sql("""
                CREATE VIRTUAL TABLE memory USING fts5(at UNINDEXED, app, title, body, tokenize = "unicode61 remove_diacritics 2");
                INSERT INTO memory VALUES('2026-12-01 10:00:00','code','Plani','teksti i parë'),('2026-12-01 11:00:00','code','Plani','teksti i parë'),
                  ('2026-12-02 10:00:00','chrome','Pagesa','karta 4111111111111111'),('2026-12-02 10:01:00','chrome','Pagesa','karta 5555555555554444');
                """);
            if (version == 2) Sql("""
                CREATE TABLE snapshots(id INTEGER PRIMARY KEY, captured_at TEXT NOT NULL, last_seen_at TEXT NOT NULL DEFAULT '', app TEXT NOT NULL,
                  title TEXT NOT NULL, body TEXT NOT NULL, content_hash TEXT NOT NULL UNIQUE);
                INSERT INTO snapshots VALUES(5,'2026-12-03 10:00:00','','slack','Biseda','mesazh i ri','x');
                CREATE VIRTUAL TABLE archive_search USING fts5(snapshot_id UNINDEXED, at UNINDEXED, app, title, body);
                INSERT INTO archive_search VALUES(5,'2026-12-03 10:00:00','slack','Biseda','mesazh i ri');
                """);
        }

        for (var start = 0; start < 2; start++)
            using (var archive = new TestArchive(directory, keep: start == 0))
            {
                Assert.Equal(version == 2 ? 3 : 2, archive.Count("snapshots"));
                Assert.Contains("Plani", archive.Store.Search("teksti"));
                Assert.Equal(version == 2, archive.Store.Search("mesazh").Contains("Biseda"));
                Assert.Contains(Redactor.Card, archive.Store.Search("pagesa"));
                Assert.DoesNotContain("4111111111111111", archive.Bytes());
                Assert.Equal(0, archive.Count("sqlite_master WHERE name IN ('memory','archive_search')"));
            }
    }

    [Fact]
    public void Text_is_stored_only_once()
    {
        using var archive = new TestArchive();
        archive.Store.Add("code", "Titull", "unikale fjalia për provë");
        archive.Checkpoint();
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(archive.Bytes(), "unikale fjalia"));
    }

    [Fact]
    public void Deleting_a_period_removes_its_traces_and_nothing_else()
    {
        using var archive = new TestArchive();
        archive.AddCapture(Monday, "code", "E hëna", "zyxmonday");
        archive.AddCapture(Monday.AddDays(1), "code", "E marta", "zyxtuesday");
        archive.AddCapture(Monday.AddDays(-7), "code", "Parë sërish", "zyxagain", lastSeen: Monday.AddDays(1));
        archive.AddCapture(Monday.AddDays(2), "code", "E mërkura", "zyxwednesday");
        archive.Store.SaveEntity("zyxtuesday", "topic", "");
        archive.Store.SaveEntity("E marta", "topic", "Shënimi im");
        archive.Store.Summarize("week", "2026-W51");

        Assert.Equal(2, archive.Store.CountPeriod(Monday.AddDays(1).Date, Monday.AddDays(1).Date));
        Assert.Equal(2, archive.Store.DeletePeriod(Monday.AddDays(1).Date, Monday.AddDays(1).Date));

        Assert.Equal("Asnje rezultat.", archive.Store.Search("zyxtuesday zyxagain"));
        Assert.Contains("E hëna", archive.Store.Search("zyxmonday"));
        Assert.Contains("E mërkura", archive.Store.Search("zyxwednesday"));
        Assert.Equal(["E marta"], archive.Store.ListEntities().Select(x => x.Name));
        Assert.DoesNotContain("zyxtuesday", archive.Bytes());
        Assert.DoesNotContain("zyxagain", archive.Bytes());
    }

    [Fact]
    public void Retention_keeps_what_was_seen_recently()
    {
        using var archive = new TestArchive();
        archive.AddCapture(DateTime.Today.AddDays(-40), "code", "I vjetër", "zyxold");
        archive.AddCapture(DateTime.Today.AddDays(-40), "code", "Ende në përdorim", "zyxused", lastSeen: DateTime.Today.AddDays(-2));

        Assert.Equal(0, archive.Store.ApplyRetention(0));
        Assert.Equal(1, archive.Store.ApplyRetention(30));
        Assert.Contains("Ende në përdorim", archive.Store.Search("zyxused"));
        Assert.DoesNotContain("zyxold", archive.Bytes());
    }

    [Fact]
    public void Many_captures_leave_as_little_behind_as_one()
    {
        using var archive = new TestArchive();
        archive.AddCaptures(Enumerable.Range(0, 700).Select(i => (Monday.AddMinutes(i), "code", "E hëna", $"zyxmany{i} zyxshared")));
        archive.AddCapture(Monday.AddDays(3), "code", "E enjte", "zyxthursday zyxshared");
        Assert.Equal(700, archive.Store.DeletePeriod(Monday, Monday));
        Assert.DoesNotContain("zyxmany", archive.Bytes());
        Assert.Contains("E enjte", archive.Store.Search("zyxshared"));

        archive.AddCapture(Monday, "code", "E hëna", "zyxalone");
        Assert.Equal(1, archive.Store.DeletePeriod(Monday, Monday));
        Assert.DoesNotContain("zyxalone", archive.Bytes());
    }

    [Fact]
    public void Special_characters_are_text_and_not_patterns()
    {
        using var archive = new TestArchive();
        archive.Store.Add("code", "shënime", "zbritje 100% sot");
        archive.Store.Add("code", "tjetër", "zbritje 100 lekë sot");
        archive.Store.SaveEntity("100%", "topic", "Zbritja");
        archive.Store.SaveEntity("a_b", "topic", "Emër");
        Assert.Equal(["100%"], archive.Store.ListEntities("%").Select(x => x.Name));
        Assert.Equal(["a_b"], archive.Store.ListEntities("_").Select(x => x.Name));
        Assert.Contains("100% sot", archive.Store.Entity("100%"));
        Assert.DoesNotContain("100 lekë", archive.Store.Entity("100%"));
        Assert.Equal("Kapja nuk u gjet.", archive.Store.Open("%"));
        for (var digit = 3; digit < 10; digit++) Assert.Equal("Kapja nuk u gjet.", archive.Store.Open(digit.ToString()));
    }

    [Fact]
    public void Wipe_leaves_nothing_behind()
    {
        using var archive = new TestArchive();
        archive.Store.Add("code", "Titull", "zyxwipe");
        archive.Store.Wipe();
        Assert.DoesNotContain("zyxwipe", archive.Bytes());
        Assert.True(archive.Store.Add("code", "Titull", "pas fshirjes"));
    }
}
