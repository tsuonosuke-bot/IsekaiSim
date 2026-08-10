using System.Reflection;
using IsekaiSim.Cli.Render;
using IsekaiSim.Game.Expeditions;

namespace IsekaiSim.Tests;

public sealed class ExpeditionDemoTests
{
    [Fact]
    public void CombatFormUnavailableIsRenderedAsPresentButUnsupported()
    {
        var entry = new ExpeditionTruthEvent(
            Sequence: 1,
            Day: 3,
            Kind: ExpeditionEventKind.Encountered,
            Cause: ExpeditionEventCause.CombatFormUnavailable,
            Subject: new ExpeditionEventSubject(
                "expedition-1",
                "party-alpha",
                RegionId: "mossgrave",
                SpeciesId: "horned_hare"),
            Metrics: new ExpeditionEventMetrics(IndividualCount: 0));
        MethodInfo? formatter = typeof(ExpeditionDemo).GetMethod(
            "EncounterDescription",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(formatter);
        string description = Assert.IsType<string>(formatter.Invoke(
            null,
            [entry, new Dictionary<string, string>()]));

        Assert.Equal("探索: 対象個体群は存在するが、戦闘形態は未対応", description);
        Assert.DoesNotContain("対象を発見できず", description);
    }
}
