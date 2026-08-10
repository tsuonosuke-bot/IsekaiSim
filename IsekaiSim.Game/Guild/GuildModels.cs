using IsekaiSim.Game.Combat;

namespace IsekaiSim.Game.Guild;

/// <summary>依頼板へ掲示できる最小の目的。</summary>
public enum GuildRequestKind
{
    Survey,
    Cull,
}

/// <summary>掲示後の依頼状態。受注前と受注後を明確に分離する。</summary>
public enum GuildRequestStatus
{
    Posted,
    Accepted,
    Completed,
    ReturnedWithoutCompletion,
    NoReturn,
    Expired,
    Withdrawn,
}

/// <summary>冒険者が依頼を評価した結果の直接原因。</summary>
public enum AutonomyDecisionCause
{
    Accepted,
    RewardTooLow,
    DeadlineTooShort,
    GuildFundsUnavailable,
    PartyUnavailable,
    NoLandRoute,
    TargetUnsupported,
    SurveyIndicatesNoPopulation,
}

/// <summary>帰還者がギルドへ持ち帰った、世界についての有限な認識。</summary>
public enum GuildBeliefKind
{
    PopulationEstimate,
    PresenceConfirmed,
    NotObserved,
}

public enum GuildReportOutcome
{
    SurveyCompleted,
    ObjectiveCompleted,
    ReturnedWithoutCompletion,
}

public enum GuildPlayerEventKind
{
    RequestPosted,
    EvaluationChanged,
    RequestAccepted,
    ReportReceived,
    RequestExpired,
    RequestWithdrawn,
    PartyDidNotReturn,
    SeasonChanged,
}

/// <summary>
/// プレイヤーが依頼板へ渡せる全入力。パーティー、編成、装備、経路、戦闘方針は含めない。
/// </summary>
public sealed record PostRequestCommand
{
    public required GuildRequestKind Kind { get; init; }
    public required string TargetRegionId { get; init; }
    public required string TargetSpeciesId { get; init; }
    public required int Reward { get; init; }

    /// <summary>掲示日を0日目とした完了期限。</summary>
    public required int DeadlineDays { get; init; }
}

/// <summary>冒険者側の価値判断。プレイヤーが遠征ごとに変更するものではない。</summary>
public sealed record AutonomousPartyProfile
{
    public required string PartyId { get; init; }
    public required string Name { get; init; }
    public string Doctrine { get; init; } = "生存優先";
    public ExpeditionPolicy CombatPolicy { get; init; } = ExpeditionPolicy.SurvivalFirst;
    public int PreparationCost { get; init; } = 4;
    public int DailyCost { get; init; } = 1;
    public int ThreatCost { get; init; } = 5;
    public int UnknownRiskCost { get; init; } = 8;
    public int SurveyPreferenceDiscount { get; init; } = 2;
}

/// <summary>一つのパーティーが一つの依頼について行った、説明可能な判断。</summary>
public sealed record AutonomyDecision
{
    public required string PartyId { get; init; }
    public required AutonomyDecisionCause Cause { get; init; }
    public required int RequiredReward { get; init; }
    public required int ExpectedDurationDays { get; init; }
    public required bool HadSurveyInformation { get; init; }
    public required int EstimatedThreat { get; init; }
    public required string[] Route { get; init; }
    public required ExpeditionPolicy CombatPolicy { get; init; }
}

public sealed record GuildRequestState
{
    public required string RequestId { get; init; }
    public required GuildRequestKind Kind { get; init; }
    public required string TargetRegionId { get; init; }
    public required string TargetSpeciesId { get; init; }
    public required int Reward { get; init; }
    public required long PostedDay { get; init; }
    public required long DeadlineDay { get; init; }
    public required GuildRequestStatus Status { get; init; }
    public string? AcceptedPartyId { get; init; }
    public string? ExpeditionId { get; init; }
    public long? AcceptedDay { get; init; }
    public long? CompletedDay { get; init; }
    public AutonomyDecision? LastDecision { get; init; }
}

/// <summary>帰還時にだけ作られる、プレイヤーが読める報告。</summary>
public sealed record GuildReport
{
    public required string ReportId { get; init; }
    public required string RequestId { get; init; }
    public required GuildReportOutcome Outcome { get; init; }
    public required string PartyId { get; init; }
    public required string TargetRegionId { get; init; }
    public required string TargetSpeciesId { get; init; }
    public required long ObservedDay { get; init; }
    public required long ReceivedDay { get; init; }
    public double? EstimatedPopulationLower { get; init; }
    public double? EstimatedPopulationUpper { get; init; }
    public double? DefeatedCount { get; init; }
    public int? BattleRounds { get; init; }
    public int? Casualties { get; init; }
    public required GuildMemberCondition[] Members { get; init; }
}

public sealed record GuildMemberCondition(
    string CombatantId,
    string ProfileId,
    int CurrentHp,
    int MaximumHp);

/// <summary>報告からのみ生成される信念。現在の真値を保持しない。</summary>
public sealed record GuildBelief
{
    public required string BeliefId { get; init; }
    public required string SourceReportId { get; init; }
    public required GuildBeliefKind Kind { get; init; }
    public required string RegionId { get; init; }
    public required string SpeciesId { get; init; }
    public required long ObservedDay { get; init; }
    public required long ReceivedDay { get; init; }
    public required string Confidence { get; init; }
    public double? EstimatedPopulationLower { get; init; }
    public double? EstimatedPopulationUpper { get; init; }
    public double? MinimumObserved { get; init; }
}

/// <summary>プレイヤーに既知の出来事だけを保存する。真実イベントとは分離される。</summary>
public sealed record GuildPlayerEvent
{
    public required long Sequence { get; init; }
    public required long Day { get; init; }
    public required GuildPlayerEventKind Kind { get; init; }
    public string? RequestId { get; init; }
    public string? PartyId { get; init; }
    public AutonomyDecisionCause? DecisionCause { get; init; }
    public string? ReportId { get; init; }
}

/// <summary>調査隊が帰るまでプレイヤーへ公開しない、進行中の世界側状態。</summary>
public sealed record SurveyMissionState
{
    public required string RequestId { get; init; }
    public required string PartyId { get; init; }
    public required string[] Route { get; init; }
    public required long ObservationDay { get; init; }
    public required long ReturnDay { get; init; }
    public bool ObservationCaptured { get; init; }
    public double? ObservedPopulation { get; init; }
}
