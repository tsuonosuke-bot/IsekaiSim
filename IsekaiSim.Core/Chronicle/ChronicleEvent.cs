using IsekaiSim.Core.Sim;

namespace IsekaiSim.Core.Chronicle;

public enum EventKind
{
    ClimateShift,
    PopulationBoom,
    PopulationCollapse,
    Famine,
    LocalExtinction,
    GlobalExtinction,
    Arrival,
    Barrens,
    BlightSpread,

    /// <summary>開墾された。</summary>
    Cultivated,

    /// <summary>畑が荒れた。</summary>
    Abandoned,
}

/// <summary>
/// 年代記に刻まれた一行。
/// 誰も観測していなくても起きた事実であり、プレイヤーがこれを直接読めるとは限らない
/// （将来、冒険者の報告を経由した「信念」層を被せるための素の真実）。
/// </summary>
public sealed class ChronicleEvent
{
    public required int Year { get; init; }
    public required Season Season { get; init; }
    public required EventKind Kind { get; init; }
    public required string Text { get; init; }
    public required EventCause Cause { get; init; }
    public required EventSubject Subject { get; init; }
    public required EventMetrics Metrics { get; init; }

    /// <summary>従来の単一地域参照。複数地域または世界対象なら null。</summary>
    public string? RegionId => Subject switch
    {
        RegionEventSubject subject => subject.RegionId,
        RegionalSpeciesEventSubject subject => subject.RegionId,
        _ => null,
    };

    /// <summary>従来の種参照。種を対象にしない出来事なら null。</summary>
    public string? SpeciesId => Subject switch
    {
        SpeciesEventSubject subject => subject.SpeciesId,
        RegionalSpeciesEventSubject subject => subject.SpeciesId,
        MultiRegionSpeciesEventSubject subject => subject.SpeciesId,
        _ => null,
    };

    /// <summary>重大さ (0.0〜1.0)。年代記を要約するときの足切りに使う。</summary>
    public double Severity { get; init; } = 0.5;

    public string Stamp => $"{Year}年 {WorldClock.SeasonName(Season)}";

    public override string ToString() => $"[{Stamp}] {Text}";
}
