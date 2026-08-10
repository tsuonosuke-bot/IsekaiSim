using IsekaiSim.Core.Sim;

namespace IsekaiSim.Core.Chronicle;

/// <summary>世界に起きたことの記録。歴史そのもの。</summary>
public sealed class Chronicle
{
    private readonly List<ChronicleEvent> _events = new();

    public IReadOnlyList<ChronicleEvent> Events => _events;

    /// <summary>
    /// この年までの出来事は記録しない。
    /// 開闢時の配置が釣り合いへ落ち着くまでの揺れは世界の歴史ではなく、こちらの初期値の都合でしかない。
    /// </summary>
    public int SuppressBeforeYear { get; set; }

    public void Record(ChronicleEvent e)
    {
        if (e.Year <= SuppressBeforeYear) return;
        _events.Add(e);
    }

    public void Record(
        WorldClock clock,
        EventKind kind,
        string text,
        double severity = 0.5,
        string? regionId = null,
        string? speciesId = null)
    {
        Record(new ChronicleEvent
        {
            Year = clock.Year,
            Season = clock.Season,
            Kind = kind,
            Text = text,
            Severity = severity,
            RegionId = regionId,
            SpeciesId = speciesId,
        });
    }

    public IEnumerable<ChronicleEvent> Significant(double minSeverity) =>
        _events.Where(e => e.Severity >= minSeverity);

    public IEnumerable<ChronicleEvent> InYearRange(int fromYear, int toYear) =>
        _events.Where(e => e.Year >= fromYear && e.Year <= toYear);

    public IEnumerable<IGrouping<int, ChronicleEvent>> ByYear() =>
        _events.GroupBy(e => e.Year).OrderBy(g => g.Key);
}
