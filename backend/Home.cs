using System.Globalization;

partial class Store
{
    public object Home(DateTime day)
    {
        string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var from = Key(day);
        var until = Key(day.AddDays(1));
        var streak = 0;
        using (var days = Run("SELECT DISTINCT substr(started_at,1,10) AS day FROM activity WHERE started_at < $p0 ORDER BY day DESC", Key(DateTime.Today.AddDays(1))).ExecuteReader())
        {
            var expected = DateTime.Today;
            while (days.Read())
            {
                if (streak == 0 && days.GetString(0) == Key(expected.AddDays(-1))) expected = expected.AddDays(-1);
                if (days.GetString(0) != Key(expected)) break;
                streak++;
                expected = expected.AddDays(-1);
            }
        }
        var total = (long)Run("SELECT COUNT(*) FROM snapshots").ExecuteScalar()!;
        var recent = new List<object>();
        using (var rows = Run("SELECT id,app,title,captured_at FROM snapshots ORDER BY captured_at DESC,id DESC LIMIT 4").ExecuteReader())
            while (rows.Read()) recent.Add(new { id=rows.GetInt64(0), app=rows.GetString(1), title=rows.GetString(2), at=rows.GetString(3) });
        var activity = new List<object>();
        using (var rows = Run("""
            SELECT app,substr(started_at,12,5),SUM(seconds) FROM activity
            WHERE started_at >= $p0 AND started_at < $p1
            GROUP BY app,substr(started_at,12,5) ORDER BY started_at
            """, from, until).ExecuteReader())
            while (rows.Read()) activity.Add(new { app=rows.GetString(0), start=rows.GetString(1), seconds=rows.GetInt64(2) });
        var tasks = new List<object>();
        using (var rows = Run("SELECT id,title,done FROM tasks ORDER BY done,id DESC").ExecuteReader())
            while (rows.Read()) tasks.Add(new {id=rows.GetInt64(0), title=rows.GetString(1), done=rows.GetBoolean(2)});
        return new { streak,total,recent,activity,tasks };
    }

    public bool ChangeTask(string action, long id, string title)
    {
        return action switch {
            "add" when title.Length is > 0 and <= 240 => Run("INSERT INTO tasks(title) VALUES($p0)",title).ExecuteNonQuery()==1,
            "toggle" => Run("UPDATE tasks SET done=1-done WHERE id=$p0",id).ExecuteNonQuery()==1,
            "delete" => Run("DELETE FROM tasks WHERE id=$p0",id).ExecuteNonQuery()==1,
            _ => false
        };
    }
}
