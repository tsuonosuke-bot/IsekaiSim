using IsekaiSim.Cli.Data;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Guild;
using System.Text.Json;

namespace IsekaiSim.Tests;

public sealed class GuildRequestBoardTests
{
    private const int PrototypeSeed = 20260810;

    [Fact]
    public void SurveyReportMakesTheSameFourteenSilverHuntAcceptable()
    {
        (GuildSession guild, Simulation simulation, _) = CreatePrototype();
        double populationAtStart = simulation.World.Map["mossgrave"].CountOf("horned_hare");
        double massAtStart = simulation.World.Map.TotalMass;
        string huntId = guild.PostRequest(Hunt(reward: 14, deadlineDays: 10));
        string surveyId = guild.PostRequest(Survey(reward: 8, deadlineDays: 5));

        guild.AdvanceDays(1);

        GuildRequestState huntWaiting = Assert.IsType<GuildRequestState>(guild.FindRequest(huntId));
        Assert.Equal(GuildRequestStatus.Posted, huntWaiting.Status);
        Assert.Equal(AutonomyDecisionCause.RewardTooLow, huntWaiting.LastDecision?.Cause);
        Assert.Equal(22, huntWaiting.LastDecision?.RequiredReward);
        Assert.False(huntWaiting.LastDecision?.HadSurveyInformation);
        Assert.Equal(GuildRequestStatus.Accepted, guild.FindRequest(surveyId)?.Status);
        Assert.Equal(22, guild.Treasury);

        guild.AdvanceDays(4);

        Assert.Equal(GuildRequestStatus.Completed, guild.FindRequest(surveyId)?.Status);
        Assert.Equal(GuildRequestStatus.Posted, guild.FindRequest(huntId)?.Status);
        GuildBelief estimate = Assert.Single(guild.Beliefs);
        Assert.Equal(GuildBeliefKind.PopulationEstimate, estimate.Kind);
        Assert.Equal(600_000.0, estimate.EstimatedPopulationLower);
        Assert.Equal(800_000.0, estimate.EstimatedPopulationUpper);
        Assert.Equal(populationAtStart, simulation.World.Map["mossgrave"].CountOf("horned_hare"));
        Assert.Equal(massAtStart, simulation.World.Map.TotalMass, precision: 8);

        guild.AdvanceDays(1);

        GuildRequestState huntAccepted = Assert.IsType<GuildRequestState>(guild.FindRequest(huntId));
        Assert.Equal(GuildRequestStatus.Accepted, huntAccepted.Status);
        Assert.Equal(14, huntAccepted.LastDecision?.RequiredReward);
        Assert.True(huntAccepted.LastDecision?.HadSurveyInformation);
        Assert.NotNull(huntAccepted.LastDecision);
        Assert.Equal(["ashen_plain", "darkwood", "mossgrave"], huntAccepted.LastDecision.Route);
        Assert.Equal(ExpeditionPolicy.SurvivalFirst, huntAccepted.LastDecision?.CombatPolicy);
        Assert.Equal("party-alpha", huntAccepted.AcceptedPartyId);
        Assert.Equal(8, guild.Treasury);

        guild.AdvanceDays(1);
        double massBeforeBattle = simulation.World.Map.TotalMass;
        double nutrientsBeforeBattle = simulation.World.Map["mossgrave"].Nutrients;
        double populationBeforeBattle = simulation.World.Map["mossgrave"].CountOf("horned_hare");
        guild.AdvanceDays(1);

        Assert.Equal(populationBeforeBattle - 1.0,
            simulation.World.Map["mossgrave"].CountOf("horned_hare"), precision: 8);
        Assert.Equal(0.004, simulation.World.FindSpecies("horned_hare")!.UnitMass, precision: 8);
        Assert.Equal(nutrientsBeforeBattle + 0.004,
            simulation.World.Map["mossgrave"].Nutrients, precision: 8);
        Assert.Equal(massBeforeBattle, simulation.World.Map.TotalMass, precision: 8);

        guild.AdvanceDays(2);

        Assert.Equal(GuildRequestStatus.Completed, guild.FindRequest(huntId)?.Status);
        Assert.Equal(1, guild.CompletedSeasonTicks);
        GuildReport huntReport = guild.Reports.Single(report => report.RequestId == huntId);
        Assert.Equal(GuildReportOutcome.ObjectiveCompleted, huntReport.Outcome);
        Assert.Equal(1.0, huntReport.DefeatedCount);
        Assert.Equal(2, huntReport.BattleRounds);
        Assert.Null(huntReport.EstimatedPopulationLower);
        Assert.Null(huntReport.EstimatedPopulationUpper);
        Assert.Contains(huntReport.Members, member =>
            member.ProfileId == "adv_0001" && member.CurrentHp == 64 && member.MaximumHp == 72);
        Assert.Contains(huntReport.Members, member =>
            member.ProfileId == "adv_0004" && member.CurrentHp == 70 && member.MaximumHp == 70);
        Assert.Contains(guild.Beliefs, belief =>
            belief.Kind == GuildBeliefKind.PresenceConfirmed && belief.MinimumObserved == 1.0);
        double expectedMass = simulation.World.InitialTotalMass + simulation.World.CumulativeNutrientInflow;
        double tolerance = Math.Max(1e-6, expectedMass * 1e-11);
        Assert.InRange(Math.Abs(simulation.World.Map.TotalMass - expectedMass), 0.0, tolerance);
    }

    [Fact]
    public void TwentyTwoSilverBuysUnknownRiskAndImpossibleDeadlineStillRefuses()
    {
        (GuildSession direct, _, _) = CreatePrototype();
        string directId = direct.PostRequest(Hunt(reward: 22, deadlineDays: 5));

        direct.AdvanceDays(5);

        Assert.Equal(GuildRequestStatus.Completed, direct.FindRequest(directId)?.Status);
        Assert.Equal(8, direct.Treasury);
        Assert.DoesNotContain(direct.Beliefs, belief => belief.Kind == GuildBeliefKind.PopulationEstimate);
        Assert.True(direct.FindRequest(directId)?.LastDecision?.HadSurveyInformation == false);

        (GuildSession rushed, _, _) = CreatePrototype();
        string rushedId = rushed.PostRequest(Hunt(reward: 30, deadlineDays: 4));
        rushed.AdvanceDays(1);

        Assert.Equal(GuildRequestStatus.Posted, rushed.FindRequest(rushedId)?.Status);
        Assert.Equal(AutonomyDecisionCause.DeadlineTooShort, rushed.FindRequest(rushedId)?.LastDecision?.Cause);
        Assert.Equal(30, rushed.Treasury);
        rushed.AdvanceDays(3);
        Assert.Equal(GuildRequestStatus.Expired, rushed.FindRequest(rushedId)?.Status);
        Assert.Equal(30, rushed.Treasury);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public void SaveResumeAtEachMissionPhaseMatchesContinuousRun(int checkpointDay)
    {
        (GuildSession continuous, _, MonsterDefinition[] monsters) = CreatePrototype();
        _ = continuous.PostRequest(Hunt(reward: 14, deadlineDays: 10));
        _ = continuous.PostRequest(Survey(reward: 8, deadlineDays: 5));
        continuous.AdvanceDays(checkpointDay);

        string checkpoint = GuildSaveSerializer.Serialize(continuous);
        GuildSession resumed = GuildSaveSerializer.Deserialize(checkpoint).RestoreInto(
            TestWorldFactory.CreateSimulation(PrototypeSeed).World,
            monsters);

        continuous.AdvanceDays(10 - checkpointDay);
        resumed.AdvanceDays(10 - checkpointDay);

        Assert.Equal(GuildSaveSerializer.Serialize(continuous), GuildSaveSerializer.Serialize(resumed));
    }

    [Fact]
    public void SameSeedAndBoardProduceTheSameCampaignAndExtraRejectedNoticeDoesNotChangeCombat()
    {
        (GuildSession first, _, _) = CreatePrototype();
        string firstHunt = first.PostRequest(Hunt(reward: 22, deadlineDays: 5));
        first.AdvanceDays(5);

        (GuildSession second, _, _) = CreatePrototype();
        string secondHunt = second.PostRequest(Hunt(reward: 22, deadlineDays: 5));
        _ = second.PostRequest(Survey(reward: 1, deadlineDays: 10));
        second.AdvanceDays(5);

        GuildReport firstReport = first.Reports.Single(report => report.RequestId == firstHunt);
        GuildReport secondReport = second.Reports.Single(report => report.RequestId == secondHunt);
        Assert.Equal(firstReport.BattleRounds, secondReport.BattleRounds);
        Assert.Equal(firstReport.Casualties, secondReport.Casualties);
        Assert.Equal(firstReport.Members, secondReport.Members);
        Assert.Equal(
            JsonSerializer.Serialize(GuildSave.Capture(first).Campaign.Expeditions.Single().Battle),
            JsonSerializer.Serialize(GuildSave.Capture(second).Campaign.Expeditions.Single().Battle));

        (GuildSession replay, _, _) = CreatePrototype();
        _ = replay.PostRequest(Hunt(reward: 22, deadlineDays: 5));
        replay.AdvanceDays(5);
        Assert.Equal(GuildSaveSerializer.Serialize(first), GuildSaveSerializer.Serialize(replay));
    }

    [Fact]
    public void PlayerCommandCannotSpecifyPartyFormationRouteOrCombatPolicy()
    {
        string[] propertyNames = typeof(PostRequestCommand).GetProperties()
            .Select(property => property.Name)
            .ToArray();

        Assert.Equal(
            ["Kind", "TargetRegionId", "TargetSpeciesId", "Reward", "DeadlineDays"],
            propertyNames);
        Assert.DoesNotContain("PartyId", propertyNames);
        Assert.DoesNotContain("Route", propertyNames);
        Assert.DoesNotContain("Policy", propertyNames);
        Assert.DoesNotContain("Formation", propertyNames);

        string[] playerMethods = typeof(IGuildRequestBoard).GetMethods()
            .Select(method => method.Name)
            .ToArray();
        Assert.Contains("PostRequest", playerMethods);
        Assert.Contains("WithdrawRequest", playerMethods);
        Assert.DoesNotContain("StartExpedition", playerMethods);
        Assert.DoesNotContain("CaptureSave", playerMethods);
        Assert.DoesNotContain(typeof(IGuildRequestBoard).GetProperties(), property =>
            property.Name is "World" or "Simulation" or "Campaign");
    }

    [Fact]
    public void AutonomousFormationUsesWeaponsAndReturnedCollectionsAreDefensiveCopies()
    {
        (GuildSession guild, _, _) = CreatePrototype();
        GuildSave before = GuildSave.Capture(guild);
        PartyState party = Assert.Single(before.Campaign.Parties);
        Assert.Equal("adv_0001", party.Members[0]?.Profile.Id);
        Assert.Equal("adv_0004", party.Members[3]?.Profile.Id);

        string requestId = guild.PostRequest(Hunt(reward: 22, deadlineDays: 5));
        guild.AdvanceDays(1);
        GuildRequestState exposed = Assert.IsType<GuildRequestState>(guild.FindRequest(requestId));
        Assert.NotNull(exposed.LastDecision);
        exposed.LastDecision.Route.AsSpan().Fill("tampered");

        GuildRequestState current = Assert.IsType<GuildRequestState>(guild.FindRequest(requestId));
        Assert.NotNull(current.LastDecision);
        Assert.Equal(["ashen_plain", "darkwood", "mossgrave"], current.LastDecision.Route);
    }

    private static (GuildSession Guild, Simulation Simulation, MonsterDefinition[] Monsters) CreatePrototype()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(PrototypeSeed);
        MonsterDefinition[] monsters = MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory).ToArray();
        AdventurerDefinition[] adventurers = MasterLoader.LoadAdventurers(TestWorldFactory.DataDirectory).ToArray();
        var campaign = new CampaignSession(simulation, monsters);
        campaign.RegisterParty(AutonomousPartyPlanner.CreateParty(
            "party-alpha",
            "アルファ隊",
            "ashen_plain",
            adventurers));
        campaign.AdvanceDays(82);
        var profile = new AutonomousPartyProfile
        {
            PartyId = "party-alpha",
            Name = "アルファ隊",
            Doctrine = "報告を重視し、生還を優先する",
            CombatPolicy = ExpeditionPolicy.SurvivalFirst,
        };
        return (new GuildSession(campaign, monsters, [profile], treasury: 30, boardCapacity: 2),
            simulation,
            monsters);
    }

    private static PostRequestCommand Survey(int reward, int deadlineDays) => new()
    {
        Kind = GuildRequestKind.Survey,
        TargetRegionId = "mossgrave",
        TargetSpeciesId = "horned_hare",
        Reward = reward,
        DeadlineDays = deadlineDays,
    };

    private static PostRequestCommand Hunt(int reward, int deadlineDays) => new()
    {
        Kind = GuildRequestKind.Cull,
        TargetRegionId = "mossgrave",
        TargetSpeciesId = "horned_hare",
        Reward = reward,
        DeadlineDays = deadlineDays,
    };
}
