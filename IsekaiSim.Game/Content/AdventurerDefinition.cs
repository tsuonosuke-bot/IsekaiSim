namespace IsekaiSim.Game.Content;

/// <summary>
/// 最小遠征で使う冒険者マスター。
/// AIRPGの能力値と装備のうち、現在の戦闘式に必要な値だけを保持する。
/// </summary>
public sealed class AdventurerDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int Threat { get; init; } = 1;
    public required CombatAttributesDefinition Stats { get; init; }
    public required WeaponDefinition Weapon { get; init; }
    public required ArmorDefinition Armor { get; init; }
}

public sealed class WeaponDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string AttackKind { get; init; } = "Physical";
    public required string DamageDice { get; init; }
    public int BasePv { get; init; }
    public int MaxStatBonus { get; init; }
    public bool IsRanged { get; init; }
    public CombatBonusDefinition Bonus { get; init; } = new();
}

public sealed class ArmorDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public CombatBonusDefinition Bonus { get; init; } = new();
}

/// <summary>装備由来の加算値。AIRPGのStatBlockから最小項目だけを移したもの。</summary>
public sealed class CombatBonusDefinition
{
    public int Hp { get; init; }
    public int San { get; init; }
    public int Av { get; init; }
    public int Mav { get; init; }
    public int Pv { get; init; }
    public int Mpv { get; init; }
    public int Dv { get; init; }
    public int ToHit { get; init; }
}
