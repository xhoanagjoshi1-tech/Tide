sealed record DayCount(DateOnly Day, int Minutes, int Searches);

partial class Store
{
    // Only how many searches there were. The words are not kept.
    public void CountSearch() =>
        Run("INSERT INTO searches(day,count) VALUES($p0,1) ON CONFLICT(day) DO UPDATE SET count=count+1", Day(DateTime.Today)).ExecuteNonQuery();

    public List<DayCount> Counts(DateOnly first, DateOnly last)
    {
        var from = first.ToDateTime(TimeOnly.MinValue);
        var minutes = Time(from, last.ToDateTime(TimeOnly.MinValue)).Days.ToDictionary(x => x.Day, x => (int)Math.Min(1440, x.Seconds / 60));
        var searches = new Dictionary<string, int>();
        using (var r = Run("SELECT day,count FROM searches WHERE day>=$p0", Day(from)).ExecuteReader())
            while (r.Read()) searches[r.GetString(0)] = r.GetInt32(1);
        return Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays)
            .Select(day => (day, key: Day(day.ToDateTime(TimeOnly.MinValue))))
            .Select(x => new DayCount(x.day, minutes.GetValueOrDefault(x.key), searches.GetValueOrDefault(x.key))).ToList();
    }
}
