using System.Text.Json.Serialization;

namespace IsekaiSim.Game.Combat;

/// <summary>装備・スキルを解決済みとみなす、戦闘用の不変プロフィール。</summary>
public sealed record CombatProfile(
    string Id,
    int Vitality,
    int Mental,
    int Strength,
    int Agility,
    int Intelligence,
    int Constitution,
    Dice DamageDice,
    int WeaponBasePv = QudCombatRules.DefaultWeaponPv,
    int MaxStatBonus = QudCombatRules.UnlimitedStatBonus,
    AttackKind AttackKind = AttackKind.Physical,
    bool IsRanged = false,
    int HpBonus = 0,
    int SanBonus = 0,
    int AvBonus = 0,
    int MavBonus = 0,
    int DvBonus = 0,
    int ToHitBonus = 0,
    int PvBonus = 0,
    int MpvBonus = 0,
    int Threat = 1)
{
    [JsonIgnore]
    public int MaxHp => Math.Max(1, (Vitality * 10 + Constitution * 5) / 2 + HpBonus);

    [JsonIgnore]
    public int MaxMorale => Mental * 10 + SanBonus;

    [JsonIgnore]
    public int Av => QudCombatRules.Modifier(Constitution) + AvBonus;

    [JsonIgnore]
    public int Mav => QudCombatRules.Modifier(Mental) + MavBonus;

    [JsonIgnore]
    public int Dv => QudCombatRules.BaseDv + QudCombatRules.Modifier(Agility) + DvBonus;

    [JsonIgnore]
    public int ToHit => QudCombatRules.Modifier(Agility) + ToHitBonus;

    [JsonIgnore]
    public int AttackStatModifier => QudCombatRules.Modifier(
        AttackKind == AttackKind.Magic ? Intelligence : Strength);

    [JsonIgnore]
    public int AttackPvBonus => AttackKind == AttackKind.Magic ? MpvBonus : PvBonus;

    [JsonIgnore]
    public int EffectivePv => QudCombatRules.EffectivePv(
        WeaponBasePv,
        AttackStatModifier,
        MaxStatBonus,
        AttackPvBonus);
}
