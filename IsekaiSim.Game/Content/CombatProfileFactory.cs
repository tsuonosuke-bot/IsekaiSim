using IsekaiSim.Game.Combat;

namespace IsekaiSim.Game.Content;

/// <summary>AIRPG由来のコンテンツ定義を、戦闘エンジンの入力へ変換する唯一の境界。</summary>
public static class CombatProfileFactory
{
    private const int UnlimitedStatBonus = 99;
    private const string DefaultNaturalDamageDice = "1d2";

    /// <summary>
    /// この縦切りだけで解決できる自然攻撃型か。装備IDを持つ敵は装備マスター統合後に扱う。
    /// </summary>
    public static bool CanCreate(MonsterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Stats is not null &&
               definition.NaturalAttack is not null &&
               !RequiresUnimplementedCombatData(definition);
    }

    public static CombatProfile Create(MonsterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (RequiresUnimplementedCombatData(definition))
        {
            throw new NotSupportedException(
                $"モンスター '{definition.Id}' は未統合の装備またはスキルを必要とします。" +
                "最小戦闘では装備・スキルを持たない自然攻撃型だけを解決できます。");
        }
        CombatAttributesDefinition stats = definition.Stats
            ?? throw new InvalidDataException($"モンスター '{definition.Id}' に能力値がありません。");
        NaturalAttackDefinition attack = definition.NaturalAttack
            ?? throw new InvalidDataException($"モンスター '{definition.Id}' に自然攻撃がありません。");

        string damageDice = string.IsNullOrWhiteSpace(attack.DamageDice)
            ? DefaultNaturalDamageDice
            : attack.DamageDice;

        return new CombatProfile(
            definition.Id,
            stats.Vitality,
            stats.Mental,
            stats.Strength,
            stats.Agility,
            stats.Intelligence,
            stats.Constitution,
            Dice.Parse(damageDice),
            WeaponBasePv: attack.Pv,
            MaxStatBonus: UnlimitedStatBonus,
            AttackKind: ParseAttackKind(attack.AttackKind, definition.Id),
            IsRanged: false,
            AvBonus: attack.Av,
            MavBonus: attack.Mav,
            Threat: QudCombatRules.ClampThreat(definition.Threat));
    }

    public static CombatProfile Create(AdventurerDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        CombatAttributesDefinition stats = definition.Stats;
        WeaponDefinition weapon = definition.Weapon;
        ArmorDefinition armor = definition.Armor;
        AttackKind attackKind = ParseAttackKind(weapon.AttackKind, definition.Id);

        return new CombatProfile(
            definition.Id,
            stats.Vitality,
            stats.Mental,
            stats.Strength,
            stats.Agility,
            stats.Intelligence,
            stats.Constitution,
            Dice.Parse(weapon.DamageDice),
            WeaponBasePv: weapon.BasePv,
            MaxStatBonus: weapon.MaxStatBonus,
            AttackKind: attackKind,
            IsRanged: weapon.IsRanged || attackKind != AttackKind.Physical,
            HpBonus: weapon.Bonus.Hp + armor.Bonus.Hp,
            SanBonus: weapon.Bonus.San + armor.Bonus.San,
            AvBonus: weapon.Bonus.Av + armor.Bonus.Av,
            MavBonus: weapon.Bonus.Mav + armor.Bonus.Mav,
            DvBonus: weapon.Bonus.Dv + armor.Bonus.Dv,
            ToHitBonus: weapon.Bonus.ToHit + armor.Bonus.ToHit,
            PvBonus: weapon.Bonus.Pv + armor.Bonus.Pv,
            MpvBonus: weapon.Bonus.Mpv + armor.Bonus.Mpv,
            Threat: QudCombatRules.ClampThreat(definition.Threat));
    }

    public static CombatProfile FromMonster(MonsterDefinition definition) => Create(definition);

    public static CombatProfile FromAdventurer(AdventurerDefinition definition) => Create(definition);

    private static bool RequiresUnimplementedCombatData(MonsterDefinition definition) =>
        !string.IsNullOrWhiteSpace(definition.WeaponId) ||
        !string.IsNullOrWhiteSpace(definition.ArmorId) ||
        !string.IsNullOrWhiteSpace(definition.ShieldId) ||
        !string.IsNullOrWhiteSpace(definition.OffHandId) ||
        (definition.SkillIds?.Count ?? 0) > 0;

    private static AttackKind ParseAttackKind(string value, string definitionId)
    {
        if (string.IsNullOrWhiteSpace(value)) return AttackKind.Physical;
        if (Enum.TryParse(value, ignoreCase: true, out AttackKind parsed)) return parsed;
        throw new InvalidDataException(
            $"戦闘定義 '{definitionId}' の攻撃種別 '{value}' は未対応です。");
    }
}
