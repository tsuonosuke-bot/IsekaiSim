namespace IsekaiSim.Game.Combat;

public enum AttackKind
{
    Physical,
    Magic,
}

public enum CombatSide
{
    Adventurers,
    Enemies,
}

public enum ExpeditionPolicy
{
    ObjectiveFirst,
    SurvivalFirst,
}

public enum RetreatReason
{
    None,
    MoraleBroken,
    SurvivalPolicy,
    BattleStalemate,
}

public enum BattleOutcome
{
    AdventurersWon,
    EnemiesWon,
    AdventurersRetreated,
}

public enum MoraleChangeCause
{
    ThreatGap,
    Damage,
    AllyDown,
}
