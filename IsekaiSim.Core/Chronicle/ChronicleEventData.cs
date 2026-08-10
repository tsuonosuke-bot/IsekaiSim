using System.Text.Json.Serialization;

namespace IsekaiSim.Core.Chronicle;

/// <summary>
/// 年代記に出来事が記録された直接の契機。
/// 推測した因果ではなく、シミュレーションが実際に検出した条件を表す。
/// </summary>
public enum EventCause
{
    ClimateAnomalyStarted,
    PopulationAboveBaseline,
    PopulationBelowBaseline,
    WidespreadStarvation,
    UndeadAnimation,
    UndeadDecay,
    Migration,
    PopulationBelowViability,
    ProducerBiomassCollapse,
    BlightThresholdCrossed,
    BlightThresholdRecovered,
    CultivationExpanded,
    CultivationAbandoned,
}

/// <summary>到来が起きた仕組み。</summary>
public enum ArrivalMechanism
{
    Migration,
    UndeadAnimation,
}

/// <summary>
/// 出来事が作用した対象。対象の組み合わせを派生型で制限し、
/// 「地域のない地域イベント」のような不正な状態を作れないようにする。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$subject")]
[JsonDerivedType(typeof(WorldEventSubject), "world")]
[JsonDerivedType(typeof(RegionEventSubject), "region")]
[JsonDerivedType(typeof(SpeciesEventSubject), "species")]
[JsonDerivedType(typeof(RegionalSpeciesEventSubject), "regionalSpecies")]
[JsonDerivedType(typeof(MultiRegionEventSubject), "multiRegion")]
[JsonDerivedType(typeof(MultiRegionSpeciesEventSubject), "multiRegionSpecies")]
public abstract record EventSubject;

public sealed record WorldEventSubject : EventSubject;

public sealed record RegionEventSubject(string RegionId) : EventSubject;

public sealed record SpeciesEventSubject(string SpeciesId) : EventSubject;

public sealed record RegionalSpeciesEventSubject(string RegionId, string SpeciesId) : EventSubject;

public sealed record MultiRegionEventSubject(string[] RegionIds) : EventSubject;

public sealed record MultiRegionSpeciesEventSubject(string[] RegionIds, string SpeciesId) : EventSubject;

/// <summary>
/// 出来事を説明する数量。イベント種別ごとの派生型により、
/// 名前のない数値や単位の取り違えを避ける。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$metrics")]
[JsonDerivedType(typeof(ClimateEventMetrics), "climate")]
[JsonDerivedType(typeof(PopulationTrendMetrics), "populationTrend")]
[JsonDerivedType(typeof(FamineMetrics), "famine")]
[JsonDerivedType(typeof(ArrivalMetrics), "arrival")]
[JsonDerivedType(typeof(ExtinctionMetrics), "extinction")]
[JsonDerivedType(typeof(BarrensMetrics), "barrens")]
[JsonDerivedType(typeof(BlightMetrics), "blight")]
[JsonDerivedType(typeof(CultivationMetrics), "cultivation")]
public abstract record EventMetrics;

public sealed record ClimateEventMetrics(
    string AnomalyName,
    int DurationYears,
    double TemperatureShift,
    double RainfallShift) : EventMetrics;

public sealed record PopulationTrendMetrics(
    double Population,
    double BaselinePopulation,
    double RatioToBaseline,
    int AffectedRegionCount) : EventMetrics;

public sealed record FamineMetrics(
    int StarvingSpeciesCount,
    int ConsumerSpeciesCount,
    double StarvingShare,
    int AffectedRegionCount) : EventMetrics;

public sealed record ArrivalMetrics(
    ArrivalMechanism Mechanism,
    double ArrivingPopulation,
    double PopulationAfter) : EventMetrics;

public sealed record ExtinctionMetrics(
    double PopulationBefore,
    double PopulationAfter,
    double BiomassReturned,
    bool Permanent) : EventMetrics;

public sealed record BarrensMetrics(
    double ProducerBiomass,
    double BaselineProducerBiomass,
    double RatioToBaseline) : EventMetrics;

public sealed record BlightMetrics(
    double LevelBefore,
    double LevelAfter,
    double NoticeThreshold) : EventMetrics;

public sealed record CultivationMetrics(
    double ShareBefore,
    double ShareAfter,
    double NoticeStep) : EventMetrics;

/// <summary>
/// 真実イベントを受け取る境界で、種別・原因・対象・数量の組み合わせを検証する。
/// requiredだけではJSONからのnullや意味の異なる型の組み合わせを防げないため、
/// 年代記へ入れる前とセーブ復元時の両方で使う。
/// </summary>
internal static class ChronicleEventValidator
{
    public static void Validate(ChronicleEvent chronicleEvent)
    {
        ArgumentNullException.ThrowIfNull(chronicleEvent);
        if (chronicleEvent.Year < 1 ||
            !Enum.IsDefined(chronicleEvent.Season) ||
            !Enum.IsDefined(chronicleEvent.Kind) ||
            !Enum.IsDefined(chronicleEvent.Cause) ||
            string.IsNullOrWhiteSpace(chronicleEvent.Text) ||
            chronicleEvent.Subject is null ||
            chronicleEvent.Metrics is null ||
            !double.IsFinite(chronicleEvent.Severity) ||
            chronicleEvent.Severity is < 0.0 or > 1.0)
        {
            throw new ArgumentException("真実イベントの共通項目が不正です。", nameof(chronicleEvent));
        }

        ValidateSubject(chronicleEvent.Subject);
        ValidateMetrics(chronicleEvent.Metrics);

        bool compatible = chronicleEvent.Kind switch
        {
            EventKind.ClimateShift =>
                chronicleEvent.Cause == EventCause.ClimateAnomalyStarted &&
                chronicleEvent.Subject is WorldEventSubject &&
                chronicleEvent.Metrics is ClimateEventMetrics,

            EventKind.PopulationBoom =>
                chronicleEvent.Cause == EventCause.PopulationAboveBaseline &&
                IsRegionalSpeciesSubject(chronicleEvent.Subject) &&
                chronicleEvent.Metrics is PopulationTrendMetrics,

            EventKind.PopulationCollapse =>
                chronicleEvent.Cause == EventCause.PopulationBelowBaseline &&
                IsRegionalSpeciesSubject(chronicleEvent.Subject) &&
                chronicleEvent.Metrics is PopulationTrendMetrics,

            EventKind.Famine =>
                chronicleEvent.Cause == EventCause.WidespreadStarvation &&
                chronicleEvent.Subject is RegionEventSubject or MultiRegionEventSubject &&
                chronicleEvent.Metrics is FamineMetrics,

            EventKind.LocalExtinction =>
                chronicleEvent.Cause is EventCause.PopulationBelowViability or EventCause.UndeadDecay &&
                chronicleEvent.Subject is RegionalSpeciesEventSubject &&
                chronicleEvent.Metrics is ExtinctionMetrics { Permanent: false },

            EventKind.GlobalExtinction =>
                chronicleEvent.Cause == EventCause.PopulationBelowViability &&
                chronicleEvent.Subject is SpeciesEventSubject &&
                chronicleEvent.Metrics is ExtinctionMetrics { Permanent: true },

            EventKind.Arrival => IsValidArrival(chronicleEvent),

            EventKind.Barrens =>
                chronicleEvent.Cause == EventCause.ProducerBiomassCollapse &&
                chronicleEvent.Subject is RegionEventSubject &&
                chronicleEvent.Metrics is BarrensMetrics,

            EventKind.BlightSpread =>
                chronicleEvent.Cause is EventCause.BlightThresholdCrossed or EventCause.BlightThresholdRecovered &&
                chronicleEvent.Subject is RegionEventSubject &&
                chronicleEvent.Metrics is BlightMetrics,

            EventKind.Cultivated =>
                chronicleEvent.Cause == EventCause.CultivationExpanded &&
                chronicleEvent.Subject is RegionEventSubject &&
                chronicleEvent.Metrics is CultivationMetrics,

            EventKind.Abandoned =>
                chronicleEvent.Cause == EventCause.CultivationAbandoned &&
                chronicleEvent.Subject is RegionEventSubject &&
                chronicleEvent.Metrics is CultivationMetrics,

            _ => false,
        };

        if (!compatible)
            throw new ArgumentException("出来事の種別・原因・対象・数量型が一致していません。", nameof(chronicleEvent));
    }

    private static bool IsRegionalSpeciesSubject(EventSubject subject) =>
        subject is RegionalSpeciesEventSubject or MultiRegionSpeciesEventSubject;

    private static bool IsValidArrival(ChronicleEvent chronicleEvent)
    {
        if (chronicleEvent.Subject is not RegionalSpeciesEventSubject ||
            chronicleEvent.Metrics is not ArrivalMetrics arrival)
        {
            return false;
        }

        return (chronicleEvent.Cause, arrival.Mechanism) switch
        {
            (EventCause.Migration, ArrivalMechanism.Migration) => true,
            (EventCause.UndeadAnimation, ArrivalMechanism.UndeadAnimation) => true,
            _ => false,
        };
    }

    private static void ValidateSubject(EventSubject subject)
    {
        switch (subject)
        {
            case WorldEventSubject:
                return;
            case RegionEventSubject value:
                RequireId(value.RegionId);
                return;
            case SpeciesEventSubject value:
                RequireId(value.SpeciesId);
                return;
            case RegionalSpeciesEventSubject value:
                RequireId(value.RegionId);
                RequireId(value.SpeciesId);
                return;
            case MultiRegionEventSubject value:
                RequireRegionIds(value.RegionIds);
                return;
            case MultiRegionSpeciesEventSubject value:
                RequireRegionIds(value.RegionIds);
                RequireId(value.SpeciesId);
                return;
            default:
                throw new ArgumentException("未対応の真実イベント対象です。", nameof(subject));
        }
    }

    private static void ValidateMetrics(EventMetrics metrics)
    {
        bool valid = metrics switch
        {
            ClimateEventMetrics value =>
                !string.IsNullOrWhiteSpace(value.AnomalyName) &&
                value.DurationYears >= 1 &&
                double.IsFinite(value.TemperatureShift) &&
                double.IsFinite(value.RainfallShift),

            PopulationTrendMetrics value =>
                IsFiniteNonNegative(value.Population) &&
                double.IsFinite(value.BaselinePopulation) && value.BaselinePopulation > 0.0 &&
                IsFiniteNonNegative(value.RatioToBaseline) &&
                value.AffectedRegionCount >= 1,

            FamineMetrics value =>
                value.StarvingSpeciesCount >= 0 &&
                value.ConsumerSpeciesCount >= 1 &&
                value.StarvingSpeciesCount <= value.ConsumerSpeciesCount &&
                IsFiniteUnit(value.StarvingShare) &&
                value.AffectedRegionCount >= 1,

            ArrivalMetrics value =>
                Enum.IsDefined(value.Mechanism) &&
                IsFiniteNonNegative(value.ArrivingPopulation) &&
                IsFiniteNonNegative(value.PopulationAfter),

            ExtinctionMetrics value =>
                IsFiniteNonNegative(value.PopulationBefore) &&
                IsFiniteNonNegative(value.PopulationAfter) &&
                IsFiniteNonNegative(value.BiomassReturned),

            BarrensMetrics value =>
                IsFiniteNonNegative(value.ProducerBiomass) &&
                double.IsFinite(value.BaselineProducerBiomass) && value.BaselineProducerBiomass > 0.0 &&
                IsFiniteNonNegative(value.RatioToBaseline),

            BlightMetrics value =>
                IsFiniteUnit(value.LevelBefore) &&
                IsFiniteUnit(value.LevelAfter) &&
                double.IsFinite(value.NoticeThreshold) && value.NoticeThreshold is > 0.0 and <= 1.0,

            CultivationMetrics value =>
                IsFiniteUnit(value.ShareBefore) &&
                IsFiniteUnit(value.ShareAfter) &&
                double.IsFinite(value.NoticeStep) && value.NoticeStep is > 0.0 and <= 1.0,

            _ => false,
        };

        if (!valid)
            throw new ArgumentException("真実イベントの数量が不正です。", nameof(metrics));
    }

    private static void RequireRegionIds(string[] regionIds)
    {
        if (regionIds is null || regionIds.Length == 0 ||
            regionIds.Any(string.IsNullOrWhiteSpace) ||
            regionIds.Distinct(StringComparer.Ordinal).Count() != regionIds.Length)
        {
            throw new ArgumentException("真実イベントの地域対象が空または重複しています。", nameof(regionIds));
        }
    }

    private static void RequireId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("真実イベントの対象IDが空です。", nameof(id));
    }

    private static bool IsFiniteNonNegative(double value) => double.IsFinite(value) && value >= 0.0;
    private static bool IsFiniteUnit(double value) => double.IsFinite(value) && value is >= 0.0 and <= 1.0;
}
