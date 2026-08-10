using IsekaiSim.Core.Ecology;

namespace IsekaiSim.Core.World;

/// <summary>
/// 世界を構成する地域ひとつ。
///
/// 物質収支の考え方:
///   地域内の総物質量 = 養分プール + 全個体群の生物量
/// 死は生物量を養分へ戻し、生産者の成長は養分を生物量へ変える。
/// つまり地域は閉じた物質循環であり、外部からの流入は岩石の風化のみ。
/// 将来「召喚の代償として世界の物質量を差し出す」とき、削られるのはこの養分プールになる。
/// </summary>
public sealed class Region
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required TerrainType Terrain { get; init; }

    /// <summary>面積 (1000km^2)。環境収容力のスケール。</summary>
    public double Area { get; init; } = 10.0;

    /// <summary>土地の肥沃さ (0.0〜2.0)。枯死により恒久的に下がりうる。</summary>
    public double Fertility { get; set; } = 1.0;

    public required ClimateProfile Climate { get; init; }

    /// <summary>世界のどの高さにあるか。</summary>
    public WorldLayer Layer { get; init; } = WorldLayer.Surface;

    /// <summary>隣接地域への道。移動と枯死の伝播はここを通る。</summary>
    public IReadOnlyList<RegionLink> Links { get; init; } = Array.Empty<RegionLink>();

    /// <summary>利用可能な養分 (t)。生産者はここから生物量を作る。</summary>
    public double Nutrients { get; set; }

    /// <summary>岩石の風化などによる養分の自然供給 (t/季)。</summary>
    public double NutrientInflow { get; init; } = 2.0;

    /// <summary>枯死の度合い (0.0〜1.0)。魔王の生態学的な足跡。</summary>
    public double BlightLevel { get; set; }

    /// <summary>
    /// 耕された土地の割合 (0.0〜1.0)。
    ///
    /// 枯死と耕作は同じ地図を逆向きに塗り替える二つの力である。
    /// 枯死は土を殺して野生を追い出し、耕作は野生を作物で置き換える。
    /// どちらも野生の収容力を削るが、耕地は緑として枯死を押し返す。
    /// 人が絶えれば畑は荒れ、押し返す力ごと失われる。
    /// </summary>
    public double Cultivation { get; set; }

    /// <summary>種Id → 個体群。</summary>
    public Dictionary<string, PopulationState> Populations { get; } = new();

    /// <summary>直近ティックの気候。</summary>
    public ClimateState CurrentClimate { get; set; }

    public double TotalBiomass => Populations.Values.Sum(p => p.Biomass);

    /// <summary>この地域が保持する総物質量。物質保存の検算に使う。</summary>
    public double TotalMass => Nutrients + TotalBiomass;

    /// <summary>枯死を考慮した実効肥沃度。</summary>
    public double EffectiveFertility => Math.Max(0.0, Fertility * (1.0 - BlightLevel));

    public PopulationState? Find(string speciesId) =>
        Populations.TryGetValue(speciesId, out var p) ? p : null;

    public double CountOf(string speciesId) => Find(speciesId)?.Count ?? 0.0;

    /// <summary>個体群を確保する。いなければ 0 個体で作る。</summary>
    public PopulationState Ensure(SpeciesDefinition species)
    {
        if (Populations.TryGetValue(species.Id, out var existing)) return existing;
        var created = new PopulationState { Species = species, Count = 0.0, Satiation = 1.0 };
        Populations[species.Id] = created;
        return created;
    }

    /// <summary>生物量を養分へ戻す。死骸の分解。</summary>
    public void ReturnToNutrients(double biomass)
    {
        if (biomass > 0) Nutrients += biomass;
    }
}
