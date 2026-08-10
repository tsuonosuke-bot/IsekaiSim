namespace IsekaiSim.Game.Content;

/// <summary>
/// AIRPGの敵マスターを、生態系の種へ接続する戦闘上の姿。
/// 生態系は個体数だけを持ち、遭遇時にこの定義から一個体の戦闘能力を組み立てる。
/// </summary>
public sealed class MonsterDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string SpeciesId { get; init; }

    /// <summary>群れの中の階級。nullなら種の基本形。</summary>
    public string? Caste { get; init; }

    /// <summary>地域個体数がこの値以上のときだけ、この階級が遭遇候補になる。</summary>
    public double MinRegionPopulation { get; init; }

    public int Exp { get; init; }
    public int Threat { get; init; }
    public CombatAttributesDefinition? Stats { get; init; }
    public NaturalAttackDefinition? NaturalAttack { get; init; }
    public string WeaponId { get; init; } = string.Empty;
    public string ArmorId { get; init; } = string.Empty;
    public string ShieldId { get; init; } = string.Empty;
    public string OffHandId { get; init; } = string.Empty;
    public IReadOnlyList<string> SkillIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<MonsterDropDefinition> DropTable { get; init; } = Array.Empty<MonsterDropDefinition>();

    public bool IsCaste => !string.IsNullOrWhiteSpace(Caste);
}

/// <summary>AIRPGと同じ6能力値。戦闘値への変換はCombatProfileFactoryに集約する。</summary>
public sealed class CombatAttributesDefinition
{
    public int Vitality { get; init; }
    public int Mental { get; init; }
    public int Strength { get; init; }
    public int Agility { get; init; }
    public int Intelligence { get; init; }
    public int Constitution { get; init; }
}

public sealed class NaturalAttackDefinition
{
    public string AttackKind { get; init; } = "Physical";
    public string DamageDice { get; init; } = string.Empty;
    public int Av { get; init; }
    public int Pv { get; init; }
    public int Mav { get; init; }
}

public sealed class MonsterDropDefinition
{
    public int Type { get; init; }
    public string? EquipmentId { get; init; }
    public string? ConsumableId { get; init; }
    public double Chance { get; init; }
    public int Quantity { get; init; } = 1;
    public bool Unique { get; init; }
}
