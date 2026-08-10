using IsekaiSim.Cli.Data;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Expeditions;
using IsekaiSim.Game.Guild;

namespace IsekaiSim.Tests;

public sealed class GuildRequestBoardEdgeTests
{
    private const int PrototypeSeed = 20260810;
    private const int PrototypeStartDay = 82;

    [Fact]
    public void AutonomousFormationKeepsFourMeleeAndOneRangedMemberUnique()
    {
        AdventurerDefinition[] masters = MasterLoader
            .LoadAdventurers(TestWorldFactory.DataDirectory)
            .ToArray();
        AdventurerDefinition melee = masters.Single(item => item.Id == "adv_0001");
        AdventurerDefinition ranged = masters.Single(item => item.Id == "adv_0004");
        AdventurerDefinition[] roster =
        [
            CloneAdventurer(melee, "melee-1"),
            CloneAdventurer(melee, "melee-2"),
            CloneAdventurer(melee, "melee-3"),
            CloneAdventurer(melee, "melee-4"),
            CloneAdventurer(ranged, "ranged-1"),
        ];

        PartyState party = AutonomousPartyPlanner.CreateParty(
            "party-five",
            "Five Member Party",
            "ashen_plain",
            roster);

        var members = party.Members.Where(member => member is not null).Select(member => member!).ToArray();
        Assert.Equal(5, members.Length);
        Assert.Equal(5, members.Select(member => member.CombatantId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(5, members.Select(member => member.Profile.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            roster.Select(member => member.Id).Order(StringComparer.Ordinal),
            members.Select(member => member.Profile.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SurveyAndCullStayPrivateAfterObservationOrBattleUntilReturn()
    {
        (GuildSession surveyGuild, _, _) = CreatePrototype();
        string surveyId = surveyGuild.PostRequest(Survey(
            "mossgrave",
            reward: 8,
            deadlineDays: 5));

        surveyGuild.AdvanceDays(3);

        SurveyMissionState hiddenSurvey = Assert.Single(GuildSave.Capture(surveyGuild).SurveyMissions);
        Assert.True(hiddenSurvey.ObservationCaptured);
        Assert.NotNull(hiddenSurvey.ObservedPopulation);
        Assert.Empty(surveyGuild.Reports);
        Assert.Empty(surveyGuild.Beliefs);
        Assert.Equal(GuildRequestStatus.Accepted, surveyGuild.FindRequest(surveyId)?.Status);

        surveyGuild.AdvanceDays(2);

        Assert.Equal(GuildRequestStatus.Completed, surveyGuild.FindRequest(surveyId)?.Status);
        Assert.Single(surveyGuild.Reports);
        Assert.Single(surveyGuild.Beliefs);

        (GuildSession cullGuild, _, _) = CreatePrototype();
        string cullId = cullGuild.PostRequest(Cull(
            "mossgrave",
            reward: 22,
            deadlineDays: 5));

        cullGuild.AdvanceDays(3);

        ExpeditionRuntimeState hiddenBattle = Assert.Single(
            GuildSave.Capture(cullGuild).Campaign.Expeditions);
        Assert.Equal(ExpeditionStage.Returning, hiddenBattle.Stage);
        Assert.NotNull(hiddenBattle.Battle);
        Assert.Empty(cullGuild.Reports);
        Assert.Empty(cullGuild.Beliefs);
        Assert.Equal(GuildRequestStatus.Accepted, cullGuild.FindRequest(cullId)?.Status);

        cullGuild.AdvanceDays(2);

        Assert.Equal(GuildRequestStatus.Completed, cullGuild.FindRequest(cullId)?.Status);
        Assert.Single(cullGuild.Reports);
        Assert.Single(cullGuild.Beliefs);
    }

    [Fact]
    public void RestoreRejectsNegativeObservedPopulationAndRollsBackInitializedWorld()
    {
        (GuildSession guild, _, MonsterDefinition[] monsters) = CreatePrototype();
        _ = guild.PostRequest(Survey("mossgrave", reward: 8, deadlineDays: 5));
        guild.AdvanceDays(3);
        GuildSave captured = GuildSave.Capture(guild);
        SurveyMissionState mission = Assert.Single(captured.SurveyMissions);
        Assert.True(mission.ObservationCaptured);
        GuildSave corrupted = captured with
        {
            SurveyMissions = [mission with { ObservedPopulation = -1.0 }],
        };
        Simulation initialized = TestWorldFactory.CreateSimulation(PrototypeSeed);
        string worldBefore = SimulationSaveSerializer.Serialize(initialized);

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(initialized.World, monsters));

        Assert.Equal(worldBefore, SimulationSaveSerializer.Serialize(initialized));
    }

    [Fact]
    public void RestoreRejectsCompletedReportWithoutItsBelief()
    {
        (GuildSession guild, _, MonsterDefinition[] monsters) = CreatePrototype();
        _ = guild.PostRequest(Survey("mossgrave", reward: 8, deadlineDays: 5));
        guild.AdvanceDays(5);
        GuildSave captured = GuildSave.Capture(guild);
        Assert.Single(captured.Reports);
        Assert.Single(captured.Beliefs);
        GuildSave corrupted = captured with { Beliefs = [] };

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            TestWorldFactory.CreateSimulation(PrototypeSeed).World,
            monsters));
    }

    [Fact]
    public void AutonomousChoiceUsesDeadlineBeforeRewardSurplusAndSurplusForEqualDeadlines()
    {
        (GuildSession urgentSurvey, _, _) = CreatePrototype();
        string laterCullId = urgentSurvey.PostRequest(Cull(
            "mossgrave",
            reward: 23,
            deadlineDays: 10));
        string earlierSurveyId = urgentSurvey.PostRequest(Survey(
            "mossgrave",
            reward: 7,
            deadlineDays: 5));

        urgentSurvey.ReviewBoard();

        Assert.Equal(GuildRequestStatus.Accepted, urgentSurvey.FindRequest(earlierSurveyId)?.Status);
        Assert.Equal(GuildRequestStatus.Posted, urgentSurvey.FindRequest(laterCullId)?.Status);

        (GuildSession equalDeadline, _, _) = CreatePrototype();
        string lowerSurplusSurveyId = equalDeadline.PostRequest(Survey(
            "mossgrave",
            reward: 7,
            deadlineDays: 10));
        string higherSurplusCullId = equalDeadline.PostRequest(Cull(
            "mossgrave",
            reward: 23,
            deadlineDays: 10));

        equalDeadline.ReviewBoard();

        Assert.Equal(GuildRequestStatus.Accepted, equalDeadline.FindRequest(higherSurplusCullId)?.Status);
        Assert.Equal(GuildRequestStatus.Posted, equalDeadline.FindRequest(lowerSurplusSurveyId)?.Status);
    }

    [Fact]
    public void ZeroPopulationSurveyPreventsCullWithSurveyIndicatesNoPopulation()
    {
        (GuildSession guild, _, _) = CreatePrototype();
        string surveyId = guild.PostRequest(Survey(
            "darkwood",
            reward: 8,
            deadlineDays: 3));
        guild.AdvanceDays(3);

        GuildReport surveyReport = Assert.Single(guild.Reports);
        Assert.Equal(surveyId, surveyReport.RequestId);
        Assert.Equal(0.0, surveyReport.EstimatedPopulationLower);
        Assert.Equal(0.0, surveyReport.EstimatedPopulationUpper);
        Assert.Equal(22, guild.Treasury);

        string cullId = guild.PostRequest(Cull(
            "darkwood",
            reward: 22,
            deadlineDays: 3));
        guild.ReviewBoard();

        GuildRequestState cull = Assert.IsType<GuildRequestState>(guild.FindRequest(cullId));
        Assert.Equal(GuildRequestStatus.Posted, cull.Status);
        Assert.Equal(AutonomyDecisionCause.SurveyIndicatesNoPopulation, cull.LastDecision?.Cause);
        Assert.True(cull.LastDecision?.HadSurveyInformation);
        Assert.Equal(22, guild.Treasury);
    }

    [Fact]
    public void LostPartyIsNotDisclosedUntilItsExpectedReturnDay()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(91);
        var strongTreant = new MonsterDefinition
        {
            Id = "test_treant",
            Name = "Test Treant",
            SpeciesId = "treant",
            Threat = 6,
            Stats = new CombatAttributesDefinition
            {
                Vitality = 20,
                Mental = 10,
                Strength = 20,
                Agility = 10,
                Intelligence = 0,
                Constitution = 20,
            },
            NaturalAttack = new NaturalAttackDefinition
            {
                DamageDice = "2d8",
                Pv = 8,
                Av = 4,
            },
        };
        var campaign = new CampaignSession(simulation, [strongTreant]);
        var fragileProfile = new CombatProfile(
            "fragile",
            Vitality: 1,
            Mental: 20,
            Strength: 0,
            Agility: 0,
            Intelligence: 0,
            Constitution: 0,
            DamageDice: new Dice(1, 1),
            WeaponBasePv: 0,
            MaxStatBonus: 0);
        var members = new CombatantState?[PartyState.FormationSize];
        members[0] = new CombatantState("fragile-1", fragileProfile, maxHp: 1, currentHp: 1);
        campaign.RegisterParty(PartyState.Create(
            "party-fragile",
            "Fragile Party",
            "ashen_plain",
            members,
            new MoraleState(200)));
        var guild = new GuildSession(
            campaign,
            [strongTreant],
            [new AutonomousPartyProfile
            {
                PartyId = "party-fragile",
                Name = "Fragile Party",
                CombatPolicy = ExpeditionPolicy.ObjectiveFirst,
            }],
            treasury: 50,
            boardCapacity: 1);
        string requestId = guild.PostRequest(new PostRequestCommand
        {
            Kind = GuildRequestKind.Cull,
            TargetRegionId = "darkwood",
            TargetSpeciesId = "treant",
            Reward = 50,
            DeadlineDays = 3,
        });

        guild.AdvanceDays(2);

        Assert.Equal(ExpeditionStage.Lost,
            Assert.Single(GuildSave.Capture(guild).Campaign.Expeditions).Stage);
        Assert.Equal(GuildRequestStatus.Accepted, guild.FindRequest(requestId)?.Status);
        Assert.DoesNotContain(guild.Events, entry => entry.Kind == GuildPlayerEventKind.PartyDidNotReturn);
        Assert.Empty(guild.Reports);
        Assert.Empty(guild.Beliefs);

        guild.AdvanceDays(1);

        Assert.Equal(GuildRequestStatus.NoReturn, guild.FindRequest(requestId)?.Status);
        Assert.Contains(guild.Events, entry => entry.Kind == GuildPlayerEventKind.PartyDidNotReturn);
        Assert.Empty(guild.Reports);
        Assert.Empty(guild.Beliefs);
    }

    private static (GuildSession Guild, Simulation Simulation, MonsterDefinition[] Monsters) CreatePrototype()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(PrototypeSeed);
        MonsterDefinition[] monsters = MasterLoader
            .LoadMonsters(TestWorldFactory.DataDirectory)
            .ToArray();
        AdventurerDefinition[] adventurers = MasterLoader
            .LoadAdventurers(TestWorldFactory.DataDirectory)
            .ToArray();
        var campaign = new CampaignSession(simulation, monsters);
        campaign.RegisterParty(AutonomousPartyPlanner.CreateParty(
            "party-alpha",
            "アルファ隊",
            "ashen_plain",
            adventurers));
        campaign.AdvanceDays(PrototypeStartDay);
        var profile = new AutonomousPartyProfile
        {
            PartyId = "party-alpha",
            Name = "アルファ隊",
            Doctrine = "報告を重視し、生還を優先する",
            CombatPolicy = ExpeditionPolicy.SurvivalFirst,
        };
        return (
            new GuildSession(campaign, monsters, [profile], treasury: 30, boardCapacity: 2),
            simulation,
            monsters);
    }

    private static PostRequestCommand Survey(
        string targetRegionId,
        int reward,
        int deadlineDays) => new()
        {
            Kind = GuildRequestKind.Survey,
            TargetRegionId = targetRegionId,
            TargetSpeciesId = "horned_hare",
            Reward = reward,
            DeadlineDays = deadlineDays,
        };

    private static PostRequestCommand Cull(
        string targetRegionId,
        int reward,
        int deadlineDays) => new()
        {
            Kind = GuildRequestKind.Cull,
            TargetRegionId = targetRegionId,
            TargetSpeciesId = "horned_hare",
            Reward = reward,
            DeadlineDays = deadlineDays,
        };

    private static AdventurerDefinition CloneAdventurer(
        AdventurerDefinition source,
        string id) => new()
        {
            Id = id,
            Name = id,
            Threat = source.Threat,
            Stats = source.Stats,
            Weapon = source.Weapon,
            Armor = source.Armor,
        };
}
