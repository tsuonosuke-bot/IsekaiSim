using IsekaiSim.Core.Sim;

namespace IsekaiSim.Core.Chronicle;

public sealed record ChronicleState(int SuppressBeforeYear, ChronicleEvent[] Events);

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
        ArgumentNullException.ThrowIfNull(e);
        ChronicleEventValidator.Validate(e);
        if (e.Year <= SuppressBeforeYear) return;
        _events.Add(e);
    }

    public void Record(
        WorldClock clock,
        EventKind kind,
        string text,
        EventCause cause,
        EventSubject subject,
        EventMetrics metrics,
        double severity = 0.5)
    {
        Record(new ChronicleEvent
        {
            Year = clock.Year,
            Season = clock.Season,
            Kind = kind,
            Text = text,
            Cause = cause,
            Subject = subject,
            Metrics = metrics,
            Severity = severity,
        });
    }

    public ChronicleState CaptureState() => new(SuppressBeforeYear, _events.ToArray());

    public void RestoreState(ChronicleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.SuppressBeforeYear < 0 || state.Events is null)
            throw new ArgumentException("年代記の保存状態が不正です。", nameof(state));
        foreach (ChronicleEvent? chronicleEvent in state.Events)
        {
            if (chronicleEvent is null)
                throw new ArgumentException("年代記にnullイベントが含まれています。", nameof(state));
            ChronicleEventValidator.Validate(chronicleEvent);
        }

        SuppressBeforeYear = state.SuppressBeforeYear;
        _events.Clear();
        _events.AddRange(state.Events);
    }

    public IEnumerable<ChronicleEvent> Significant(double minSeverity) =>
        _events.Where(e => e.Severity >= minSeverity);

    public IEnumerable<ChronicleEvent> InYearRange(int fromYear, int toYear) =>
        _events.Where(e => e.Year >= fromYear && e.Year <= toYear);

    public IEnumerable<IGrouping<int, ChronicleEvent>> ByYear() =>
        _events.GroupBy(e => e.Year).OrderBy(g => g.Key);
}
