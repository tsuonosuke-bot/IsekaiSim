using IsekaiSim.Core.Chronicle;
using IsekaiSim.Core.Ecology;

namespace IsekaiSim.Core.Sim;

/// <summary>
/// 世界を進めるだけのもの。
/// プレイヤーがいてもいなくても、Advance を呼べば世界は進む。
/// </summary>
public sealed class Simulation
{
    public WorldState World { get; }
    public BlightSystem Blight { get; }
    public CultivationSystem Cultivation { get; } = new();
    public ChronicleWatcher Watcher { get; }

    public Simulation(WorldState world, BlightSystem? blight = null, ChronicleWatcher? watcher = null)
    {
        World = world;
        Blight = blight ?? new BlightSystem(world.Rng);
        Watcher = watcher ?? new ChronicleWatcher();
    }

    /// <summary>1季ぶん進める。</summary>
    public void AdvanceSeason()
    {
        if (World.Clock.Season == Season.Spring)
        {
            var anomaly = World.Climate.AdvanceYear();
            if (anomaly is not null)
            {
                World.Chronicle.Record(
                    World.Clock,
                    EventKind.ClimateShift,
                    $"{anomaly.Name}が始まった。{anomaly.RemainingYears}年は続くだろう。",
                    severity: 0.75);
            }
        }

        EcologyTick.Run(World);

        if (World.Clock.Season == Season.Winter)
        {
            // 年の締め。今年何が起きたのかをここで判定する。
            Cultivation.AdvanceYear(World);
            Blight.AdvanceYear(World);
            Watcher.Inspect(World);
        }

        World.Clock.Advance();
    }

    public void AdvanceYear()
    {
        for (int i = 0; i < 4; i++) AdvanceSeason();
    }

    public void AdvanceYears(int years)
    {
        for (int i = 0; i < years; i++) AdvanceYear();
    }
}
