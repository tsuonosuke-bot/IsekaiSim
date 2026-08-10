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
    public CultivationSystem Cultivation { get; }
    public ChronicleWatcher Watcher { get; }
    public CampaignClock Timeline { get; }

    public Simulation(
        WorldState world,
        BlightSystem? blight = null,
        ChronicleWatcher? watcher = null,
        CultivationSystem? cultivation = null,
        CampaignClock? timeline = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        World = world;
        Blight = blight ?? new BlightSystem(world.RandomStreams.Blight);
        Watcher = watcher ?? new ChronicleWatcher();
        Cultivation = cultivation ?? new CultivationSystem();
        Timeline = timeline ?? new CampaignClock(new CampaignClockState(
            startYear: world.Clock.StartYear,
            elapsedDays: checked((long)world.Clock.TotalTicks * CampaignClock.DaysPerSeason)));

        EnsureClockAlignment();
        Timeline.SeasonBoundaryCrossed += OnSeasonBoundaryCrossed;
    }

    /// <summary>1季ぶん進める。</summary>
    public void AdvanceSeason()
    {
        long daysIntoSeason = Timeline.ElapsedDays % CampaignClock.DaysPerSeason;
        long daysToBoundary = CampaignClock.DaysPerSeason - daysIntoSeason;
        Timeline.AdvanceDays(daysToBoundary);
    }

    /// <summary>指定日数ぶんキャンペーン時間を進める。季節境界で生態系が1ティック進む。</summary>
    public void AdvanceDays(long days) => Timeline.AdvanceDays(days);

    /// <summary>指定週数ぶんキャンペーン時間を進める。季節境界で生態系が1ティック進む。</summary>
    public void AdvanceWeeks(long weeks) => Timeline.AdvanceWeeks(weeks);

    private void OnSeasonBoundaryCrossed(object? sender, SeasonBoundaryCrossedEventArgs e)
    {
        if (World.Clock.Year != e.PreviousDate.Year || World.Clock.Season != e.PreviousDate.Season)
        {
            throw new InvalidOperationException(
                $"キャンペーン時計 ({e.PreviousDate.Year}/{e.PreviousDate.Season}) と" +
                $"世界時計 ({World.Clock.Year}/{World.Clock.Season}) が一致していません。");
        }

        ResolveCurrentSeason();
        World.Clock.Advance();

        if (World.Clock.Year != e.CurrentDate.Year || World.Clock.Season != e.CurrentDate.Season)
        {
            throw new InvalidOperationException("季節処理後のキャンペーン時計と世界時計が一致していません。");
        }
    }

    private void ResolveCurrentSeason()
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
                    EventCause.ClimateAnomalyStarted,
                    new WorldEventSubject(),
                    new ClimateEventMetrics(
                        anomaly.Name,
                        anomaly.RemainingYears,
                        anomaly.TemperatureShift,
                        anomaly.RainfallShift),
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
    }

    public void AdvanceYear()
    {
        AdvanceDays(CampaignClock.DaysPerYear);
    }

    public void AdvanceYears(int years)
    {
        if (years < 0) throw new ArgumentOutOfRangeException(nameof(years), "年数は0以上である必要があります。");
        for (int i = 0; i < years; i++) AdvanceYear();
    }

    private void EnsureClockAlignment()
    {
        CampaignDate date = Timeline.CurrentDate;
        long completedSeasons = Timeline.ElapsedDays / CampaignClock.DaysPerSeason;
        if (Timeline.StartYear != World.Clock.StartYear ||
            completedSeasons != World.Clock.TotalTicks ||
            date.Year != World.Clock.Year ||
            date.Season != World.Clock.Season)
        {
            throw new ArgumentException(
                $"キャンペーン時計 ({date.Year}/{date.Season}) と" +
                $"世界時計 ({World.Clock.Year}/{World.Clock.Season}) が一致していません。",
                nameof(Timeline));
        }
    }
}
