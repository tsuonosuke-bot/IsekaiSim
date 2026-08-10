using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;

namespace IsekaiSim.Cli.Render;

/// <summary>
/// 1ティックを段階ごとに分解し、どこで物質が湧いた／消えたかを突き止める。
///
/// 「代償が明示されている」を数式の側で守るための道具。
/// 生死のどこかで物質が湧いていると、世界は静かに嘘をつき始める。
/// </summary>
public static class MassAudit
{
    public static void Run(WorldState world, int ticks = 8)
    {
        WorldReport.Heading("物質収支の追跡");

        double previous = world.Map.TotalMass;
        string previousPhase = "初期";

        EcologyTick.MassProbe = (phase, mass) =>
        {
            double delta = mass - previous;
            if (Math.Abs(delta) > 0.01)
            {
                Console.WriteLine(
                    $"    {Text.PadTo(previousPhase, 6)}→ {Text.PadTo(phase, 6)}" +
                    $"{delta,14:+#,0.00;-#,0.00}t   (総量 {mass:#,0})");
            }
            previous = mass;
            previousPhase = phase;
        };

        var simulation = new Simulation(world);
        for (int i = 0; i < ticks; i++)
        {
            Console.WriteLine();
            Console.WriteLine($"  ── {world.Clock.Stamp()}");
            simulation.AdvanceSeason();
        }

        EcologyTick.MassProbe = null;

        Console.WriteLine();
        Console.WriteLine("  「開始」直前の増加は風化による養分流入。それ以外の増減は式のどこかが漏れている。");
    }
}
