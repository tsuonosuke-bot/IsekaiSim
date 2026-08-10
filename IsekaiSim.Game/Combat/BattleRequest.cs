namespace IsekaiSim.Game.Combat;

/// <summary>最大6枠ずつの戦闘要求。添字0～2が前衛、3～5が後衛。</summary>
public sealed record BattleRequest(
    string BattleId,
    CombatantState?[] Adventurers,
    CombatantState?[] Enemies,
    MoraleState Morale,
    ExpeditionPolicy Policy = ExpeditionPolicy.ObjectiveFirst);
