using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Ecology;

public enum TrophicRole
{
    /// <summary>生産者。養分と気候から生物量を作る。</summary>
    Producer,

    /// <summary>消費者。他の生物を食う。</summary>
    Consumer,

    /// <summary>
    /// 不朽。食っても繁殖しない。枯死した土地が養分から起こし、朽ちれば土へ返る。
    /// 生態系の一員ではなく、枯死圏が土地から立ち上げている現象として扱う。
    /// </summary>
    Undead,

    /// <summary>
    /// デーモン。生態系のルールの外にいる。
    /// 老いず、繁殖せず、餓えても死なない。冒険者に討たれること以外では数が減らない。
    /// 生態系にとっては純粋な捕食圧の定数であり、極めて少数で世界に爪痕を残す。
    /// </summary>
    Demon,
}

/// <summary>食性の一項目。この種が「何を」「どれだけ好んで」食うか。</summary>
public sealed class DietEntry
{
    public required string PreySpeciesId { get; init; }

    /// <summary>選好度。高いほど優先して狩る。</summary>
    public double Preference { get; init; } = 1.0;
}

/// <summary>
/// 種の定義。個体ではなく「種」という単位で世界に存在する。
/// 数値はすべて「1季（=1ティック）あたり」。
/// </summary>
public sealed class SpeciesDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required TrophicRole Role { get; init; }

    /// <summary>1個体あたりの生物量 (t)。生産者は 1.0 とし、個体数＝生物量として扱う。</summary>
    public double UnitMass { get; init; } = 0.05;

    // ---- 生産者用 ----

    /// <summary>内的自然増加率。</summary>
    public double GrowthRate { get; init; } = 0.35;

    /// <summary>単位面積あたりの環境収容力の基準値 (t/1000km^2)。</summary>
    public double CarryingCapacityPerArea { get; init; } = 100.0;

    /// <summary>耕された土地でしか育たないか。作物はこれが true。</summary>
    public bool RequiresCultivation { get; init; }

    /// <summary>
    /// 1体が耕して維持できる土地 (1000km^2)。0 なら耕さない。
    /// 文明が「食う・食われる」以外に世界へ及ぼす唯一の力。
    /// </summary>
    public double CultivationPerCapita { get; init; }

    /// <summary>
    /// 現存量のうち、実際に餌として食べられる部分の割合。
    /// 森の幹は食えない。ここが 1.0 だと草食動物が森を根こそぎ食って共倒れする。
    /// </summary>
    public double EdibleFraction { get; init; } = 1.0;

    // ---- 消費者用 ----

    /// <summary>1個体が1季に必要とする餌の生物量 (t)。</summary>
    public double IntakePerCapita { get; init; } = 0.02;

    /// <summary>半飽和定数。1個体あたり利用可能生物量がこの値のとき満腹度0.5。</summary>
    public double HalfSaturation { get; init; } = 0.05;

    /// <summary>同化効率。食った生物量のうち自分の身になる割合。残りは養分へ戻る。</summary>
    public double AssimilationEfficiency { get; init; } = 0.35;

    public IReadOnlyList<DietEntry> Diet { get; init; } = Array.Empty<DietEntry>();

    // ---- 共通の生活史 ----

    /// <summary>満腹時の出生率。</summary>
    public double BirthRate { get; init; } = 0.30;

    /// <summary>飢えていなくても死ぬ基礎死亡率。</summary>
    public double BaseMortality { get; init; } = 0.10;

    /// <summary>この満腹度を下回ると繁殖が止まり、飢餓死が始まる。</summary>
    public double SatiationThreshold { get; init; } = 0.55;

    /// <summary>完全飢餓時に追加でかかる死亡率。</summary>
    public double StarvationMortality { get; init; } = 0.45;

    /// <summary>繁殖する季節。ここ以外では出生しない。</summary>
    public IReadOnlyList<Season> BreedingSeasons { get; init; } =
        new[] { Season.Spring, Season.Summer };

    // ---- 分布と移動 ----

    /// <summary>この地形に棲めるか。空なら全地形可。</summary>
    public IReadOnlyList<TerrainType> Habitats { get; init; } = Array.Empty<TerrainType>();

    /// <summary>
    /// 越え方。どの道を渡れるかを決める。
    /// 飛べないものはミドルオーシャンへ行けないし、飛ぶものだけが層をまたげる。
    /// </summary>
    public Locomotion Locomotion { get; init; } = Locomotion.Ground;

    /// <summary>快適な気温帯 (℃)。</summary>
    public double TemperatureOptimum { get; init; } = 14.0;

    /// <summary>気温の許容幅。広いほど気候変動に強い。</summary>
    public double TemperatureTolerance { get; init; } = 16.0;

    /// <summary>快適な降水量。</summary>
    public double RainfallOptimum { get; init; } = 1.0;
    public double RainfallTolerance { get; init; } = 0.9;

    /// <summary>
    /// 単位面積あたりの上限個体数 (体/1000km^2)。0 なら上限なし。
    ///
    /// 縄張りを張る種は、餌がいくらあっても際限なくは増えない。
    /// これがないと捕食者は獲物が尽きるまで増え、獲物を絶やし、自分も飢えて落ちる。
    /// 餌以外の歯止めを持つことが、食物網を安定させている。
    /// </summary>
    public double MaxDensityPerArea { get; init; }

    /// <summary>飢えたとき隣接地域へ逃げ出す個体の割合。0なら移動しない。</summary>
    public double Dispersal { get; init; } = 0.10;

    /// <summary>移動中に死なずに済む割合。</summary>
    public double MigrationSurvival { get; init; } = 0.7;

    /// <summary>これを下回ると地域個体群として絶滅する。</summary>
    public double ExtinctionThreshold { get; init; } = 12.0;

    /// <summary>枯死圏への耐性 (0=即死、1=無傷)。</summary>
    public double BlightResistance { get; init; } = 0.0;

    // ---- 不朽 (Undead) 専用 ----

    /// <summary>枯死が完全な土地における単位面積あたりの上限個体数 (体/1000km^2)。</summary>
    public double AnimationPerArea { get; init; }

    /// <summary>上限へ向かって1季にどれだけ起き上がるか。</summary>
    public double AnimationRate { get; init; } = 0.08;

    /// <summary>この枯死度を下回る土地では起き上がらない。</summary>
    public double AnimationBlightThreshold { get; init; } = 0.25;

    /// <summary>
    /// 周囲の不朽を増やす力。死霊術師のようなものが持つ。
    /// 1個体あたりの寄与で、地域内の合計が起き上がる上限を押し上げる。
    /// </summary>
    public double AnimationAura { get; init; }

    // ---- デーモン専用 ----

    /// <summary>
    /// 1体が1年に生み出す枯死 (0.0〜1.0 の増分)。
    ///
    /// 枯死圏は自然現象ではなく、デーモンが世界に残す傷でもある。
    /// 枯死ゼロの土地にも、デーモンが立つだけで枯死が生まれる。
    /// 数値としては小さいが、これが「その地に居るだけで世界を蝕む」を成立させている。
    /// </summary>
    public double BlightGenerationPerCapita { get; init; }

    /// <summary>年代記に載せる価値のある種か。雑多な種でログを埋めないため。</summary>
    public bool Notable { get; init; } = true;

    public string Describe() => $"{Name} ({Id})";

    public bool CanLiveIn(TerrainType terrain) =>
        Habitats.Count == 0 || Habitats.Contains(terrain);

    /// <summary>気候の快適さ (0.0〜1.0)。</summary>
    public double ClimateSuitability(ClimateState climate)
    {
        double tempScore = Gaussian(climate.Temperature, TemperatureOptimum, TemperatureTolerance);
        double rainScore = Gaussian(climate.Rainfall, RainfallOptimum, RainfallTolerance);
        return tempScore * rainScore;
    }

    private static double Gaussian(double value, double optimum, double tolerance)
    {
        if (tolerance <= 0.0001) return value == optimum ? 1.0 : 0.0;
        double z = (value - optimum) / tolerance;
        return Math.Exp(-0.5 * z * z);
    }
}
