using IsekaiSim.Game.Combat;

namespace IsekaiSim.Game.Expeditions;

/// <summary>遠征が日単位で進むときの現在地。</summary>
public enum ExpeditionStage
{
    Outbound,
    Searching,
    Returning,
    Completed,
    Lost,
}

/// <summary>遠征全体から見た戦闘結果。</summary>
public enum ExpeditionBattleOutcome
{
    Pending,
    Victory,
    Retreated,
    Defeat,
    Stalemate,
    NoEncounter,
}

/// <summary>機械可読な遠征イベントの種類。</summary>
public enum ExpeditionEventKind
{
    Departed,
    Travelled,
    Arrived,
    Encountered,
    BattleResolved,
    MoraleChanged,
    ReturnStarted,
    Returned,
    PartyLost,
}

/// <summary>表示文ではなく、イベントを起こした直接原因。</summary>
public enum ExpeditionEventCause
{
    RequestAccepted,
    RouteTraversal,
    ReturnRouteTraversal,
    TargetRegionReached,
    TargetPopulationPresent,
    TargetPopulationAbsent,
    CombatFormUnavailable,
    ObjectiveCompleted,
    VictoryRally,
    SurvivalPolicy,
    MoraleBroken,
    PartyDefeated,
    CombatStalemate,
    ReturnRouteCompleted,
}

/// <summary>
/// 遠征依頼。経路を明示し、経路探索や辞書順の変化が再現性へ影響しないようにする。
/// Route は出発地と目的地を含む。
/// </summary>
public sealed record ExpeditionOrder
{
    public required string RequestId { get; init; }
    public required string PartyId { get; init; }
    public required string OriginRegionId { get; init; }
    public required string TargetRegionId { get; init; }
    public required string TargetSpeciesId { get; init; }
    public required string[] Route { get; init; }
    public ExpeditionPolicy Policy { get; init; } = ExpeditionPolicy.ObjectiveFirst;
}

/// <summary>イベントの対象。表示名ではなく安定IDだけを保持する。</summary>
public sealed record ExpeditionEventSubject(
    string ExpeditionId,
    string PartyId,
    string? RegionId = null,
    string? SpeciesId = null,
    string? MonsterId = null);

/// <summary>イベントで実際に変化・観測された量。</summary>
public sealed record ExpeditionEventMetrics(
    int? RouteLegIndex = null,
    double? IndividualCount = null,
    double? Biomass = null,
    int? Rounds = null,
    int? Casualties = null,
    int? MoraleDelta = null,
    int? MoraleCurrent = null,
    int? MoraleMaximum = null);

/// <summary>
/// 遠征の真実イベント。日本語文を保存せず、原因・対象・数量から表示側が文章を組み立てる。
/// </summary>
public sealed record ExpeditionTruthEvent(
    long Sequence,
    long Day,
    ExpeditionEventKind Kind,
    ExpeditionEventCause Cause,
    ExpeditionEventSubject Subject,
    ExpeditionEventMetrics Metrics);

/// <summary>進行途中も保存できる遠征状態。</summary>
public sealed record ExpeditionRuntimeState
{
    public required string ExpeditionId { get; init; }
    public required ExpeditionOrder Order { get; init; }
    public required ExpeditionStage Stage { get; init; }
    public required string CurrentRegionId { get; init; }
    public required int RouteIndex { get; init; }
    public string? EncounterMonsterId { get; init; }
    public ExpeditionBattleOutcome BattleOutcome { get; init; } = ExpeditionBattleOutcome.Pending;
    public int BattleRounds { get; init; }
    public int Casualties { get; init; }
    public double DefeatedCount { get; init; }
    public double BiomassReturned { get; init; }
    public BattleResult? Battle { get; init; }
    public required long DepartedDay { get; init; }
    public long? ResolvedDay { get; init; }
    public long? ReturnedDay { get; init; }
}

/// <summary>帰還したパーティーだけが持ち帰れる依頼報告。</summary>
public sealed record ExpeditionReport
{
    public required string ExpeditionId { get; init; }
    public required string RequestId { get; init; }
    public required string PartyId { get; init; }
    public required string TargetRegionId { get; init; }
    public required string TargetSpeciesId { get; init; }
    public string? MonsterId { get; init; }
    public required ExpeditionBattleOutcome Outcome { get; init; }
    public required double DefeatedCount { get; init; }
    public required double BiomassReturned { get; init; }
    public required int Rounds { get; init; }
    public required int Casualties { get; init; }
    public required long DepartedDay { get; init; }
    public required long ReturnedDay { get; init; }
    public required string[] Route { get; init; }
}
