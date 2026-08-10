using IsekaiSim.Core.Chronicle;
using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;

namespace IsekaiSim.Cli.Render;

/// <summary>
/// 世界を人間が読める形にする。
/// ここはあくまで「開発者が神の視点で覗く窓」であって、将来プレイヤーが見る画面ではない。
/// </summary>
public static class WorldReport
{
    private const int Rule = 78;

    public static void Heading(string title)
    {
        Console.WriteLine();
        Console.WriteLine(new string('═', Rule));
        Console.WriteLine($"  {title}");
        Console.WriteLine(new string('═', Rule));
    }

    // ------------------------------------------------------------------

    public static void PrintGeography(WorldState world)
    {
        Heading("地誌");
        Console.WriteLine(
            $"{Text.PadTo("地域", 18)}{Text.PadTo("層", 6)}{Text.PadTo("地形", 10)}{Text.PadLeftTo("面積", 6)}" +
            $"{Text.PadLeftTo("肥沃", 6)}{Text.PadLeftTo("枯死", 6)}  隣接");

        foreach (var region in world.Map.Regions)
        {
            string neighbors = string.Join("・", world.Map.LinksOf(region).Select(l =>
                l.Passage == PassageKind.Land ? l.Region.Name
                                              : $"{l.Region.Name}({PassageInfo.Name(l.Passage)})"));
            Console.WriteLine(
                Text.PadTo(region.Name, 18) +
                Text.PadTo(PassageInfo.Name(region.Layer), 6) +
                Text.PadTo(TerrainInfo.Name(region.Terrain), 10) +
                Text.PadLeftTo($"{region.Area:0}", 6) +
                Text.PadLeftTo($"{region.Fertility:0.00}", 6) +
                Text.PadLeftTo($"{region.BlightLevel:0.00}", 6) +
                "  " + neighbors);
        }
    }

    public static void PrintFoodWeb(WorldState world)
    {
        Heading("食物網");

        foreach (var species in world.Species.Values.Where(s => s.Role == TrophicRole.Producer))
        {
            Console.WriteLine($"  【生産者】{Text.PadTo(species.Name, 12)} 養分から育つ");
        }

        Console.WriteLine();

        foreach (var species in world.Species.Values.Where(s => s.Role == TrophicRole.Consumer))
        {
            string prey = string.Join("、", species.Diet.Select(d =>
            {
                var target = world.FindSpecies(d.PreySpeciesId);
                string name = target?.Name ?? d.PreySpeciesId;
                return d.Preference >= 0.9 ? name : $"{name}({d.Preference:0.0})";
            }));

            Console.WriteLine($"  {Text.PadTo(species.Name, 12)} ← {prey}");
        }

        var demons = world.Species.Values.Where(s => s.Role == TrophicRole.Demon).ToList();
        if (demons.Count == 0) return;

        Console.WriteLine();
        foreach (var species in demons)
        {
            string prey = string.Join("、", species.Diet.Select(d =>
            {
                var target = world.FindSpecies(d.PreySpeciesId);
                string name = target?.Name ?? d.PreySpeciesId;
                return d.Preference >= 0.9 ? name : $"{name}({d.Preference:0.0})";
            }));

            Console.WriteLine($"  【デーモン】{Text.PadTo(species.Name, 12)} ← {prey}");
        }
    }

    // ------------------------------------------------------------------

    public static void PrintChronicle(WorldState world, double minSeverity)
    {
        Heading($"年代記  (重要度 {minSeverity:0.00} 以上)");

        var events = world.Chronicle.Significant(minSeverity).ToList();
        if (events.Count == 0)
        {
            Console.WriteLine("  特筆すべきことは何も起きなかった。");
            return;
        }

        int lastYear = -1;
        foreach (var e in events)
        {
            if (e.Year != lastYear)
            {
                Console.WriteLine();
                lastYear = e.Year;
            }
            Console.WriteLine($"  {Text.PadLeftTo($"{e.Year}", 4)}年 {Marker(e.Kind)} {e.Text}");
        }

        Console.WriteLine();
        Console.WriteLine($"  ── 記録された出来事: 全{world.Chronicle.Events.Count}件 / 表示{events.Count}件");
    }

    private static string Marker(EventKind kind) => kind switch
    {
        EventKind.ClimateShift => "天",
        EventKind.PopulationBoom => "増",
        EventKind.PopulationCollapse => "減",
        EventKind.Famine => "飢",
        EventKind.LocalExtinction => "消",
        EventKind.GlobalExtinction => "絶",
        EventKind.Arrival => "来",
        EventKind.Barrens => "荒",
        EventKind.BlightSpread => "枯",
        EventKind.Cultivated => "耕",
        EventKind.Abandoned => "荒",
        _ => "・",
    };

    // ------------------------------------------------------------------

    public static void PrintRegionState(WorldState world)
    {
        Heading("現在の世界");

        foreach (var region in world.Map.Regions)
        {
            var living = region.Populations.Values
                .Where(p => p.Count > 0.0)
                .OrderByDescending(p => p.Biomass)
                .ToList();

            Console.WriteLine();
            Console.WriteLine(
                $"■ {region.Name}  ({TerrainInfo.Name(region.Terrain)})  " +
                $"肥沃 {region.Fertility:0.00}  枯死 {region.BlightLevel:0.00}  耕地 {region.Cultivation:0.00}  " +
                $"養分 {region.Nutrients:#,0}t  生物量 {region.TotalBiomass:#,0}t");

            if (living.Count == 0)
            {
                Console.WriteLine("    何も生きていない。");
                continue;
            }

            foreach (var pop in living)
            {
                string bar = SatiationBar(pop);
                Console.WriteLine(
                    "    " +
                    Text.PadTo(pop.Species.Name, 12) +
                    Text.PadLeftTo(Text.Count(pop.Count), 9) +
                    Text.PadLeftTo($"{pop.Biomass:#,0}t", 9) +
                    $"  満腹 {bar} {pop.Satiation:0.00}");
            }
        }
    }

    private static string SatiationBar(PopulationState pop)
    {
        int filled = (int)Math.Round(Math.Clamp(pop.Satiation, 0, 1) * 8);
        return new string('#', filled) + new string('.', 8 - filled);
    }

    // ------------------------------------------------------------------

    public static void PrintTrajectories(WorldState world, HistoryRecorder history, int years)
    {
        Heading($"{years}年の推移");
        Console.WriteLine($"  {Text.PadTo("種", 14)}{Text.PadLeftTo("初期", 8)} {Text.PadTo("", 60)} {Text.PadLeftTo("現在", 8)}");
        Console.WriteLine();

        foreach (var species in world.Species.Values)
        {
            var series = history.CountsOf(species.Id);
            if (series.Count == 0) continue;

            string status = world.IsGloballyExtinct(species.Id)
                ? $"絶滅({world.GloballyExtinct[species.Id]}年)"
                : Text.Count(series[^1]);

            Console.WriteLine(
                "  " +
                Text.PadTo(species.Name, 14) +
                Text.PadLeftTo(Text.Count(series[0]), 8) + " " +
                Text.PadTo(Sparkline.Render(series, 60), 60) + " " +
                Text.PadLeftTo(status, 12));
        }

        Console.WriteLine();
        Console.WriteLine("  " + Text.PadTo("枯死圏の拡大", 14) + Text.PadLeftTo("", 8) + " " +
                          Sparkline.Render(history.BlightRatio, 60) +
                          $"  {world.BlightRatio:0.00}");
        Console.WriteLine("  " + Text.PadTo("世界の総生物量", 14) + Text.PadLeftTo("", 8) + " " +
                          Sparkline.Render(history.TotalBiomass, 60) +
                          $"  {history.TotalBiomass[^1]:#,0}t");
    }

    // ------------------------------------------------------------------

    public static void PrintMassBalance(WorldState world)
    {
        Heading("物質収支の検算");

        double expected = world.InitialTotalMass + world.CumulativeNutrientInflow;
        double actual = world.Map.TotalMass;
        double drift = actual - expected;
        double driftRatio = expected > 0 ? drift / expected : 0.0;

        Console.WriteLine($"  開闢時の総物質量 : {world.InitialTotalMass,14:#,0.0} t");
        Console.WriteLine($"  風化による流入   : {world.CumulativeNutrientInflow,14:#,0.0} t");
        Console.WriteLine($"  期待される総量   : {expected,14:#,0.0} t");
        Console.WriteLine($"  実際の総量       : {actual,14:#,0.0} t");
        Console.WriteLine($"  誤差             : {drift,14:#,0.0} t  ({driftRatio:P3})");
        Console.WriteLine();
        Console.WriteLine(Math.Abs(driftRatio) < 0.001
            ? "  物質は保存されている。ルールは曲がっていない。"
            : "  ※ 物質が保存されていない。生死のどこかで物質が湧くか消えている。");
    }
}
