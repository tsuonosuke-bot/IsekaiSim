using System.Text.Json.Serialization;

namespace IsekaiSim.Game.Combat;

public sealed record CombatantSnapshot(
    string CombatantId,
    string ProfileId,
    CombatSide Side,
    int Slot,
    int MaxHp,
    int CurrentHp,
    bool IsAlive);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$combatEvent")]
[JsonDerivedType(typeof(BattleStartedEvent), "battleStarted")]
[JsonDerivedType(typeof(RoundStartedEvent), "roundStarted")]
[JsonDerivedType(typeof(AttackResolvedEvent), "attackResolved")]
[JsonDerivedType(typeof(CombatantDownedEvent), "combatantDowned")]
[JsonDerivedType(typeof(MoraleChangedEvent), "moraleChanged")]
[JsonDerivedType(typeof(BattleEndedEvent), "battleEnded")]
public abstract record CombatEvent;

public sealed record BattleStartedEvent(
    int AdventurerCount,
    int EnemyCount,
    int Morale,
    int MaxMorale)
    : CombatEvent;

public sealed record RoundStartedEvent(int Round, int ActionIndex)
    : CombatEvent;

public sealed record AttackResolvedEvent(
    int Round,
    int ActionIndex,
    string ActorId,
    string TargetId,
    CombatSide ActorSide,
    AttackKind AttackKind,
    int HitRoll,
    int HitTotal,
    int TargetDv,
    bool Hit,
    bool Critical,
    int Pv,
    int TargetAv,
    int Penetrations,
    int Damage,
    int TargetHpBefore,
    int TargetHpAfter)
    : CombatEvent;

public sealed record CombatantDownedEvent(
    int Round,
    int ActionIndex,
    string CombatantId,
    CombatSide Side)
    : CombatEvent;

public sealed record MoraleChangedEvent(
    int Round,
    int ActionIndex,
    MoraleChangeCause Cause,
    int Delta,
    int Current,
    int Maximum)
    : CombatEvent;

public sealed record BattleEndedEvent(
    int Round,
    int ActionIndex,
    BattleOutcome Outcome,
    RetreatReason RetreatReason)
    : CombatEvent;

public sealed record BattleResult(
    string BattleId,
    BattleOutcome Outcome,
    RetreatReason RetreatReason,
    int Rounds,
    int Actions,
    int Morale,
    int MaxMorale,
    CombatantSnapshot[] Combatants,
    CombatEvent[] Events);
