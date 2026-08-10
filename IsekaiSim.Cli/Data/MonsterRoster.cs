namespace IsekaiSim.Cli.Data;

/// <summary>
/// Guild Simulator から移入した、モンスターの「戦闘上の姿」。
///
/// 生態系が扱うのは種と個体数だけで、強さも階級も知らない。
/// ここはその橋渡しで、遭遇層（冒険者が実際に出くわす場面）を作るときに読む。
/// いまはまだ誰も戦わないので、定義の整合だけを検査している。
/// </summary>
public sealed class MonsterEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>この姿がどの生態系種のものか。</summary>
    public required string SpeciesId { get; init; }

    /// <summary>
    /// 階級。null なら種そのものの姿。
    /// 射手・呪術師・頭目は別の生き物ではなく、群れが大きくなったときに現れる役割。
    /// </summary>
    public string? Caste { get; init; }

    /// <summary>その地域の個体数がこれを超えると、この階級が現れうる。</summary>
    public double MinRegionPopulation { get; init; }

    public int Exp { get; init; }

    /// <summary>脅威度。上流が付けている強さの階級。</summary>
    public int Threat { get; init; }

    public MonsterStats? Stats { get; init; }

    /// <summary>牙や爪など、装備によらない固有の攻撃。</summary>
    public NaturalAttack? NaturalAttack { get; init; }

    public string WeaponId { get; init; } = string.Empty;
    public string ArmorId { get; init; } = string.Empty;
    public string ShieldId { get; init; } = string.Empty;
    public string OffHandId { get; init; } = string.Empty;
    public IReadOnlyList<string> SkillIds { get; init; } = Array.Empty<string>();

    /// <summary>
    /// 倒したときに落ちるもの。
    /// 資源→加工のループを生態系に繋ぐ唯一の線なので、遭遇層より先に持っておく。
    /// </summary>
    public IReadOnlyList<MonsterDrop> DropTable { get; init; } = Array.Empty<MonsterDrop>();

    public bool IsCaste => !string.IsNullOrEmpty(Caste);
}

public sealed class NaturalAttack
{
    public string AttackKind { get; init; } = string.Empty;
    public string DamageDice { get; init; } = string.Empty;
    public int Av { get; init; }
    public int Pv { get; init; }
    public int Mav { get; init; }
}

public sealed class MonsterDrop
{
    public int Type { get; init; }
    public string? EquipmentId { get; init; }
    public string? ConsumableId { get; init; }
    public double Chance { get; init; }
    public int Quantity { get; init; } = 1;
    public bool Unique { get; init; }
}

public sealed class MonsterStats
{
    public int Vitality { get; init; }
    public int Mental { get; init; }
    public int Strength { get; init; }
    public int Agility { get; init; }
    public int Intelligence { get; init; }
    public int Constitution { get; init; }
}
