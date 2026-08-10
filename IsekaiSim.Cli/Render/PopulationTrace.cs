using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;

namespace IsekaiSim.Cli.Render;

/// <summary>
/// ひとつの個体群を年ごとに追い、増減の内訳を並べる。
/// 「餌は足りているのに減る」ような、表からは見えない死に方を突き止めるための窓。
/// </summary>
public static class PopulationTrace
{
    public static void Run(WorldState world, string regionId, string speciesId, int years)
    {
        var region = world.Map.Find(regionId);
        var species = world.FindSpecies(speciesId);
        if (region is null || species is null)
        {
            Console.Error.WriteLine($"地域 '{regionId}' か種 '{speciesId}' が見つかりません。");
            return;
        }

        WorldReport.Heading($"{region.Name} の {species.Name} を追う");
        Console.WriteLine($"  {Text.PadTo("年", 5)}{Text.PadLeftTo("個体数", 11)}{Text.PadLeftTo("満腹", 7)}" +
                          $"{Text.PadLeftTo("出生", 10)}{Text.PadLeftTo("自然死", 10)}" +
                          $"{Text.PadLeftTo("捕食死", 10)}{Text.PadLeftTo("流出", 9)}{Text.PadLeftTo("流入", 9)}");

        var simulation = new Simulation(world);
        for (int y = 0; y < years; y++)
        {
            double births = 0, deaths = 0, predation = 0, out_ = 0, in_ = 0;
            for (int s = 0; s < 4; s++)
            {
                simulation.AdvanceSeason();
                var tick = region.Find(speciesId);
                if (tick is null) continue;
                births += tick.LastBirths; deaths += tick.LastDeaths;
                predation += tick.LastPredationLoss;
                out_ += tick.LastEmigrants; in_ += tick.LastImmigrants;
            }

            var pop = region.Find(speciesId);
            if (pop is null) continue;

            Console.WriteLine(
                "  " + Text.PadTo($"{world.Clock.Year}", 5) +
                Text.PadLeftTo(Text.Count(pop.Count), 11) +
                Text.PadLeftTo($"{pop.Satiation:0.00}", 7) +
                Text.PadLeftTo(Text.Count(births), 10) +
                Text.PadLeftTo(Text.Count(deaths), 10) +
                Text.PadLeftTo(Text.Count(predation), 10) +
                Text.PadLeftTo(Text.Count(out_), 9) +
                Text.PadLeftTo(Text.Count(in_), 9));
        }

        Console.WriteLine();
        Console.WriteLine("  ※ 内訳はその年の4季ぶんの合計。");
    }
}
