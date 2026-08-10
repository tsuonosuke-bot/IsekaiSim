using IsekaiSim.Core.Chronicle;
using IsekaiSim.Core.Ecology;

namespace IsekaiSim.Core.Sim;

public sealed record CultivationSystemState(
    double ClearingRate,
    double FallowRate,
    Dictionary<string, int> AnnouncedSteps);

/// <summary>
/// 開墾と荒廃。文明が地図を塗り替える速さ。
///
/// 枯死圏と対になる力で、どちらも野生の収容力を削る。
/// ただし畑は緑なので枯死を押し返す ——
/// 人が居るあいだは前線が保たれ、人が絶えれば畑が荒れて枯死が入ってくる。
/// </summary>
public sealed class CultivationSystem
{
    /// <summary>1年に開墾できる割合の上限。</summary>
    public double ClearingRate { get; init; } = 0.06;

    /// <summary>耕す者が居なくなった畑が荒れていく速さ。</summary>
    public double FallowRate { get; init; } = 0.10;

    /// <summary>年代記に載せる耕作率の刻み。</summary>
    private const double NoticeStep = 0.25;

    private readonly Dictionary<string, int> _announced = new();

    public CultivationSystemState CaptureState() => new(
        ClearingRate,
        FallowRate,
        new Dictionary<string, int>(_announced, StringComparer.Ordinal));

    public static CultivationSystem FromState(CultivationSystemState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!double.IsFinite(state.ClearingRate) || state.ClearingRate < 0.0 ||
            !double.IsFinite(state.FallowRate) || state.FallowRate < 0.0 ||
            state.AnnouncedSteps is null)
        {
            throw new ArgumentException("耕作システムの保存状態が不正です。", nameof(state));
        }

        var restored = new CultivationSystem
        {
            ClearingRate = state.ClearingRate,
            FallowRate = state.FallowRate,
        };
        foreach ((string regionId, int step) in state.AnnouncedSteps)
        {
            if (string.IsNullOrWhiteSpace(regionId))
                throw new ArgumentException("耕作通知済み地域が空です。", nameof(state));
            restored._announced.Add(regionId, step);
        }
        return restored;
    }

    public void AdvanceYear(WorldState world)
    {
        foreach (var region in world.Map.Regions)
        {
            double workforce = 0.0;
            foreach (var pop in region.Populations.Values)
            {
                if (pop.Species.CultivationPerCapita <= 0.0 || pop.Count <= 0.0) continue;
                workforce += pop.Count * pop.Species.CultivationPerCapita;
            }

            // 耕せるのは病んでいない土だけ
            double desired = region.Area > 0.0
                ? Math.Clamp(workforce / region.Area, 0.0, 1.0 - region.BlightLevel)
                : 0.0;

            double before = region.Cultivation;

            region.Cultivation = desired > region.Cultivation
                ? Math.Min(desired, region.Cultivation + ClearingRate)
                : Math.Max(desired, region.Cultivation - FallowRate);

            Announce(world, region, before);
        }
    }

    private void Announce(WorldState world, World.Region region, double before)
    {
        int step = (int)(region.Cultivation / NoticeStep);
        int previous = _announced.GetValueOrDefault(region.Id, (int)(before / NoticeStep));
        if (step == previous) return;

        _announced[region.Id] = step;

        string text = step > previous
            ? $"{region.Name}の野が畑に変わっていく。耕地は{region.Cultivation:P0}に達した。"
            : $"{region.Name}の畑が荒れた。耕地は{region.Cultivation:P0}まで退いている。";

        world.Chronicle.Record(
            world.Clock,
            step > previous ? EventKind.Cultivated : EventKind.Abandoned,
            text,
            step > previous ? EventCause.CultivationExpanded : EventCause.CultivationAbandoned,
            new RegionEventSubject(region.Id),
            new CultivationMetrics(before, region.Cultivation, NoticeStep),
            severity: 0.75);
    }
}
