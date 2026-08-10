using IsekaiSim.Core.Chronicle;

namespace IsekaiSim.Core.Sim;

public sealed record BlightSystemState(
    double DeepeningRate,
    double SpreadRate,
    double RecoveryRate,
    double FertilityErosion,
    string[] AnnouncedRegions);

/// <summary>
/// 枯死圏の拡大。
///
/// これは戦うべき敵ではなく「進行している現象」として実装する。
/// 世界には終わりがあり、それは誰かが介入しなければ確実に来る。
///
/// ただし現象には発生源がある。デーモンが立つ土地は、枯死がまだゼロでも病み始める。
/// 冒険者がデーモンを討てば、その土地は種を蒔かれなくなる ——
/// 枯死との唯一の戦い方が、ここに開いている。
/// </summary>
public sealed class BlightSystem
{
    private readonly GameRandom _rng;

    /// <summary>既に枯れた土地が、さらに深く枯れていく速さ。</summary>
    public double DeepeningRate { get; init; } = 0.010;

    /// <summary>隣接地域へ滲み出す速さ。</summary>
    public double SpreadRate { get; init; } = 0.018;

    /// <summary>緑が押し返す速さ。生きた生態系だけが枯死を止められる。</summary>
    public double RecoveryRate { get; init; } = 0.120;

    /// <summary>枯死が土地の肥沃度を恒久的に削る速さ。ここは戻らない。</summary>
    public double FertilityErosion { get; init; } = 0.0025;

    /// <summary>年代記に載せる閾値。</summary>
    private const double NoticeThreshold = 0.15;

    private readonly HashSet<string> _announced = new();

    public BlightSystem(GameRandom rng)
    {
        _rng = rng;
    }

    public BlightSystemState CaptureState() => new(
        DeepeningRate,
        SpreadRate,
        RecoveryRate,
        FertilityErosion,
        _announced.OrderBy(id => id, StringComparer.Ordinal).ToArray());

    public static BlightSystem FromState(GameRandom rng, BlightSystemState state)
    {
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(state);
        if (!double.IsFinite(state.DeepeningRate) || state.DeepeningRate < 0.0 ||
            !double.IsFinite(state.SpreadRate) || state.SpreadRate < 0.0 ||
            !double.IsFinite(state.RecoveryRate) || state.RecoveryRate < 0.0 ||
            !double.IsFinite(state.FertilityErosion) || state.FertilityErosion < 0.0 ||
            state.AnnouncedRegions is null)
        {
            throw new ArgumentException("枯死システムの保存状態が不正です。", nameof(state));
        }

        var restored = new BlightSystem(rng)
        {
            DeepeningRate = state.DeepeningRate,
            SpreadRate = state.SpreadRate,
            RecoveryRate = state.RecoveryRate,
            FertilityErosion = state.FertilityErosion,
        };
        foreach (string regionId in state.AnnouncedRegions)
        {
            if (string.IsNullOrWhiteSpace(regionId) || !restored._announced.Add(regionId))
                throw new ArgumentException("枯死通知済み地域が空または重複しています。", nameof(state));
        }
        return restored;
    }

    public void AdvanceYear(WorldState world)
    {
        var additions = new Dictionary<string, double>();

        foreach (var region in world.Map.Regions)
        {
            double demonSeed = DemonBlightSeed(region);
            if (region.BlightLevel <= 0.0 && demonSeed <= 0.0) continue;

            // 深化: 既に病んだ土地はさらに病む。デーモンは枯死ゼロの土地にも種を蒔く。
            double deepen = DeepeningRate * region.BlightLevel * (1.0 - region.BlightLevel) + demonSeed;
            additions[region.Id] = additions.GetValueOrDefault(region.Id) + deepen;

            // 伝播: 隣へ滲む
            foreach (var neighbor in world.Map.NeighborsOf(region))
            {
                double resistance = 1.0 + neighbor.Fertility; // 豊かな土地ほど粘る
                double bleed = SpreadRate * region.BlightLevel / resistance * _rng.Jitter(0.35);
                if (bleed <= 0.0) continue;
                additions[neighbor.Id] = additions.GetValueOrDefault(neighbor.Id) + bleed;
            }
        }

        foreach (var region in world.Map.Regions)
        {
            double gain = additions.GetValueOrDefault(region.Id);

            // 緑が濃い土地は枯死を押し返す。生きている生態系だけが防波堤になる。
            double recovery = RecoveryRate * Greenness(region) * region.BlightLevel;
            double net = gain - recovery;

            if (Math.Abs(net) < 1e-9 && region.BlightLevel <= 0.0) continue;

            double before = region.BlightLevel;
            region.BlightLevel = Math.Clamp(region.BlightLevel + net, 0.0, 1.0);

            // 侵された土地は痩せていく。この損失は元に戻らない。
            region.Fertility = Math.Max(
                0.0,
                region.Fertility - FertilityErosion * region.BlightLevel);

            if (before < NoticeThreshold &&
                region.BlightLevel >= NoticeThreshold &&
                _announced.Add(region.Id))
            {
                world.Chronicle.Record(
                    world.Clock,
                    EventKind.BlightSpread,
                    $"{region.Name}の土が変わり始めた。草の伸びが鈍い。",
                    EventCause.BlightThresholdCrossed,
                    new RegionEventSubject(region.Id),
                    new BlightMetrics(before, region.BlightLevel, NoticeThreshold),
                    severity: 0.7);
            }

            if (before >= NoticeThreshold && region.BlightLevel < NoticeThreshold * 0.5)
            {
                _announced.Remove(region.Id);
                world.Chronicle.Record(
                    world.Clock,
                    EventKind.BlightSpread,
                    $"{region.Name}に緑が戻り始めた。土が息を吹き返している。",
                    EventCause.BlightThresholdRecovered,
                    new RegionEventSubject(region.Id),
                    new BlightMetrics(before, region.BlightLevel, NoticeThreshold * 0.5),
                    severity: 0.7);
            }
        }
    }

    /// <summary>その地域に立つデーモンが、1年にどれだけ枯死を蒔くか。</summary>
    private static double DemonBlightSeed(Core.World.Region region)
    {
        double total = 0.0;
        foreach (var pop in region.Populations.Values)
        {
            if (pop.Species.Role != Ecology.TrophicRole.Demon) continue;
            if (pop.Count <= 0.0) continue;
            total += pop.Count * pop.Species.BlightGenerationPerCapita;
        }
        return total;
    }

    /// <summary>
    /// その土地がどれだけ緑に覆われているか (0.0〜1.0)。
    /// 基準はその土地に本来育ちうる量そのものなので、データの縮尺を変えても壊れない。
    /// </summary>
    private static double Greenness(Core.World.Region region)
    {
        double biomass = 0.0;
        double potential = 0.0;

        foreach (var pop in region.Populations.Values)
        {
            if (pop.Species.Role != Ecology.TrophicRole.Producer) continue;
            biomass += pop.Biomass;

            // 作物は耕された分の土地にしか育たない。潜在量も同じだけに絞らないと、
            // 「畑にできる土地が広い」というだけで緑が薄く見え、耕すほど枯死が勝ってしまう。
            double landShare = pop.Species.RequiresCultivation
                ? region.Cultivation
                : 1.0 - region.Cultivation;

            // 枯死込みの収容力を基準にすると「枯れるほど緑が濃く見える」ことになるため、
            // 素の肥沃度で本来の収容力を測る。
            potential += region.Area * region.Fertility
                       * pop.Species.CarryingCapacityPerArea * landShare;
        }

        if (potential <= 0.0) return 0.0;
        return Math.Clamp(biomass / potential, 0.0, 1.0);
    }
}
