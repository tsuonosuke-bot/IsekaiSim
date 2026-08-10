using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Chronicle;

/// <summary>
/// 世界の状態を毎年見比べて、「事件」と呼べる変化だけを年代記へ落とす。
///
/// ここが年代記の質を決める。全部を記録すると歴史ではなくログになるので、
/// 平常時の揺らぎは黙って捨て、逸脱だけを書く。
/// さらに、同じ異変が各地で同時に起きたときは1行にまとめる。
/// 「3つの地域で兎が減った」ではなく「その年、兎が消えた」と書くのが歴史の書き方だから。
/// </summary>
public sealed class ChronicleWatcher
{
    /// <summary>移動平均に対して何倍になったら「大発生」とみなすか。</summary>
    public double BoomRatio { get; init; } = 2.8;

    /// <summary>移動平均に対して何倍まで落ちたら「激減」とみなすか。</summary>
    public double CollapseRatio { get; init; } = 0.30;

    /// <summary>同じ事件を繰り返し書かないためのクールダウン（年）。</summary>
    public int Cooldown { get; init; } = 12;

    /// <summary>荒廃の再報告はさらに長く待つ。緑は季節でも揺れる。</summary>
    public int BarrenCooldown { get; init; } = 40;

    /// <summary>この数以上の地域で同時に起きたら、世界規模の出来事として1行にまとめる。</summary>
    public int WorldScaleRegions { get; init; } = 3;

    private readonly Dictionary<string, int> _lastReported = new();
    private readonly HashSet<string> _barrenRegions = new();

    private readonly record struct Candidate(
        EventKind Kind,
        string Tag,
        string? SpeciesId,
        string? SpeciesName,
        string RegionId,
        string RegionName,
        double Magnitude);

    public void Inspect(WorldState world)
    {
        var candidates = new List<Candidate>();

        foreach (var region in world.Map.Regions)
        {
            CollectPopulationEvents(region, candidates);
            CollectFamine(region, candidates);
            InspectBarrens(world, region);
        }

        Emit(world, candidates);
    }

    // ------------------------------------------------------------------

    private void CollectPopulationEvents(Region region, List<Candidate> candidates)
    {
        foreach (var pop in region.Populations.Values)
        {
            var sp = pop.Species;
            if (!sp.Notable || pop.Count <= 0.0 || pop.Baseline <= 0.0) continue;

            // 根付いて何世代か経った個体群だけを見る。流入直後の増減は事件ではない。
            if (pop.TicksEstablished < 40) continue;

            double floor = sp.ExtinctionThreshold * 8.0;
            double ratio = pop.Count / pop.Baseline;

            if (ratio > BoomRatio && pop.Count > floor)
            {
                candidates.Add(new Candidate(
                    EventKind.PopulationBoom, "boom", sp.Id, sp.Name,
                    region.Id, region.Name, ratio / BoomRatio));
            }
            else if (ratio < CollapseRatio && pop.Baseline > floor)
            {
                candidates.Add(new Candidate(
                    EventKind.PopulationCollapse, "collapse", sp.Id, sp.Name,
                    region.Id, region.Name, CollapseRatio / Math.Max(ratio, 0.01)));
            }
        }
    }

    private static void CollectFamine(Region region, List<Candidate> candidates)
    {
        int starving = 0;
        int total = 0;

        foreach (var pop in region.Populations.Values)
        {
            var sp = pop.Species;
            if (sp.Role == TrophicRole.Producer || pop.Count <= 0.0) continue;
            total++;
            if (pop.Satiation < sp.SatiationThreshold * 0.6) starving++;
        }

        if (total >= 3 && starving >= 3)
        {
            candidates.Add(new Candidate(
                EventKind.Famine, "famine", null, null,
                region.Id, region.Name, (double)starving / total));
        }
    }

    // ------------------------------------------------------------------

    private void Emit(WorldState world, List<Candidate> candidates)
    {
        // 同じ異変が各地で同時に起きているなら、世界規模の一行にまとめる
        foreach (var group in candidates.GroupBy(c => (c.Kind, c.SpeciesId)))
        {
            var items = group.ToList();
            string suffix = CauseHint(world);

            if (items.Count >= WorldScaleRegions)
            {
                var first = items[0];
                string key = $"world/{first.Kind}/{first.SpeciesId}/{first.Tag}";
                if (!Allow(world, key)) continue;

                double magnitude = items.Average(i => i.Magnitude);
                string text = first.Kind switch
                {
                    EventKind.PopulationBoom =>
                        $"この年、{first.SpeciesName}が世界中で膨れ上がった。{items.Count}つの地を埋め尽くしている。",
                    EventKind.PopulationCollapse =>
                        $"この年、{first.SpeciesName}が世界中で数を落とした。{items.Count}つの地から姿が薄れた。",
                    _ =>
                        $"{items.Count}つの地で獣が飢えている。",
                };

                world.Chronicle.Record(
                    world.Clock, first.Kind, text + suffix,
                    severity: Math.Clamp(0.75 + magnitude * 0.05, 0.75, 1.0),
                    speciesId: first.SpeciesId);
                continue;
            }

            foreach (var item in items)
            {
                string key = $"{item.RegionId}/{item.SpeciesId}/{item.Tag}";
                if (!Allow(world, key)) continue;

                string text = item.Kind switch
                {
                    EventKind.PopulationBoom =>
                        $"{item.RegionName}で{item.SpeciesName}が異常に増えている。",
                    EventKind.PopulationCollapse =>
                        $"{item.RegionName}の{item.SpeciesName}が急激に数を減らした。",
                    _ =>
                        $"{item.RegionName}一帯で獣が飢えている。狩れるものが残っていない。",
                };

                world.Chronicle.Record(
                    world.Clock, item.Kind, text + suffix,
                    severity: Math.Clamp(0.5 + item.Magnitude * 0.05, 0.5, 0.72),
                    regionId: item.RegionId,
                    speciesId: item.SpeciesId);
            }
        }
    }

    /// <summary>
    /// 異常気象のさなかに起きた異変には、その事実を添える。
    /// 因果を断定はしない。並べるところまでが記録者の仕事で、繋ぐのは読み手の仕事。
    /// </summary>
    private static string CauseHint(WorldState world) =>
        world.Climate.ActiveAnomaly is { } anomaly ? $"（{anomaly.Name}のさなか）" : string.Empty;

    private bool Allow(WorldState world, string key, int? cooldown = null)
    {
        if (_lastReported.TryGetValue(key, out int lastYear) &&
            world.Clock.Year - lastYear < (cooldown ?? Cooldown))
        {
            return false;
        }

        _lastReported[key] = world.Clock.Year;
        return true;
    }

    // ------------------------------------------------------------------

    private void InspectBarrens(WorldState world, Region region)
    {
        double producerBiomass = 0.0;
        double producerBaseline = 0.0;
        foreach (var pop in region.Populations.Values)
        {
            if (pop.Species.Role != TrophicRole.Producer) continue;
            producerBiomass += pop.Biomass;
            producerBaseline += pop.Baseline * pop.Species.UnitMass;
        }

        if (producerBaseline <= 1.0) return;

        bool barren = producerBiomass < producerBaseline * 0.15;

        // 振れ幅の大きい地域は緑が減っては戻るを繰り返す。
        // 毎回書くと「緑が失われた」が何度も並んで、事件に見えなくなる。
        if (barren && _barrenRegions.Add(region.Id) && Allow(world, $"{region.Id}/barren", BarrenCooldown))
        {
            world.Chronicle.Record(
                world.Clock,
                EventKind.Barrens,
                $"{region.Name}から緑が失われた。裸の土が広がっている。",
                severity: 0.9,
                regionId: region.Id);
        }
        else if (!barren && producerBiomass > producerBaseline * 0.5)
        {
            _barrenRegions.Remove(region.Id);
        }
    }
}
