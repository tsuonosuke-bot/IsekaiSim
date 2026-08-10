using IsekaiSim.Cli.Data;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Expeditions;

namespace IsekaiSim.Tests;

public sealed class MinimalExpeditionTests
{
    private const int ExpeditionSeed = 20260810;

    [Fact]
    public void MinimalExpeditionTravelsFightsReturnsAndReportsWithoutCreatingMatter()
    {
        CampaignSession session = CreateStandardCampaign(ExpeditionSeed);
        double populationBefore = session.Simulation.World.Map["mossgrave"].CountOf("horned_hare");
        double massBefore = session.Simulation.World.Map.TotalMass;
        string expeditionId = session.StartExpedition(StandardOrder());

        Assert.Null(session.FindReport(expeditionId));
        session.AdvanceDays(2);

        ExpeditionRuntimeState searching = Assert.IsType<ExpeditionRuntimeState>(
            session.FindExpedition(expeditionId));
        Assert.Equal(ExpeditionStage.Searching, searching.Stage);
        Assert.Equal("mossgrave", searching.CurrentRegionId);
        Assert.Null(session.FindReport(expeditionId));

        session.AdvanceDays(1);

        ExpeditionRuntimeState returning = Assert.IsType<ExpeditionRuntimeState>(
            session.FindExpedition(expeditionId));
        Assert.Equal(ExpeditionStage.Returning, returning.Stage);
        Assert.Equal(ExpeditionBattleOutcome.Victory, returning.BattleOutcome);
        Assert.NotNull(returning.Battle);
        Assert.Null(session.FindReport(expeditionId));
        Assert.Equal(
            populationBefore - 1.0,
            session.Simulation.World.Map["mossgrave"].CountOf("horned_hare"),
            precision: 8);
        AssertMassEqual(massBefore, session.Simulation.World.Map.TotalMass);

        session.AdvanceDays(2);

        ExpeditionRuntimeState completed = Assert.IsType<ExpeditionRuntimeState>(
            session.FindExpedition(expeditionId));
        ExpeditionReport report = Assert.IsType<ExpeditionReport>(session.FindReport(expeditionId));
        Assert.Equal(ExpeditionStage.Completed, completed.Stage);
        Assert.Equal(5, completed.ReturnedDay);
        Assert.Equal(5, session.Simulation.Timeline.ElapsedDays);
        Assert.Equal(ExpeditionBattleOutcome.Victory, report.Outcome);
        Assert.Equal(1.0, report.DefeatedCount);
        Assert.Equal("enemy_horned_rabbit", report.MonsterId);
        Assert.Equal(["ashen_plain", "darkwood", "mossgrave"], report.Route);
        Assert.Equal("ashen_plain", session.FindParty("party-alpha")?.CurrentRegionId);
        Assert.Null(session.FindParty("party-alpha")?.ActiveExpeditionId);
        AssertMassEqual(massBefore, session.Simulation.World.Map.TotalMass);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void SaveAtEachExpeditionStageResumesToTheIdenticalCampaign(int checkpointDay)
    {
        CampaignSession continuous = CreateStandardCampaign(314159);
        CampaignSession interrupted = CreateStandardCampaign(314159);
        string continuousId = continuous.StartExpedition(StandardOrder());
        string interruptedId = interrupted.StartExpedition(StandardOrder());
        Assert.Equal(continuousId, interruptedId);

        continuous.AdvanceDays(checkpointDay);
        interrupted.AdvanceDays(checkpointDay);

        string checkpoint = CampaignSaveSerializer.Serialize(interrupted);
        CampaignSave save = CampaignSaveSerializer.Deserialize(checkpoint);
        CampaignSession resumed = save.RestoreInto(
            BuildWorld(save.Simulation.RootSeed),
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory));
        Assert.Equal(
            CampaignSaveSerializer.Serialize(interrupted),
            CampaignSaveSerializer.Serialize(resumed));

        continuous.AdvanceDays(5 - checkpointDay);
        resumed.AdvanceDays(5 - checkpointDay);

        BattleResult continuousBattle = Assert.IsType<BattleResult>(continuous.FindExpedition(continuousId)?.Battle);
        BattleResult resumedBattle = Assert.IsType<BattleResult>(resumed.FindExpedition(interruptedId)?.Battle);
        Assert.Equal(continuousBattle.Outcome, resumedBattle.Outcome);
        Assert.Equal(continuousBattle.Rounds, resumedBattle.Rounds);
        Assert.Equal(continuousBattle.Actions, resumedBattle.Actions);
        Assert.Equal(
            CampaignSaveSerializer.Serialize(continuous),
            CampaignSaveSerializer.Serialize(resumed));
    }

    [Fact]
    public void TravelCrossesOneSeasonBoundaryAndEcologyTicksOnlyThere()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(77);
        simulation.AdvanceDays(CampaignClock.DaysPerSeason - 2);
        var session = CreateStandardCampaign(simulation);
        string expeditionId = session.StartExpedition(StandardOrder());

        session.AdvanceDays(5);

        Assert.Equal(1, simulation.World.Clock.TotalTicks);
        Assert.Equal(ExpeditionStage.Completed, session.FindExpedition(expeditionId)?.Stage);
        Assert.NotNull(session.FindReport(expeditionId));
    }

    [Fact]
    public void LostPartyProducesNoReturnReportAndDoesNotRemoveTheTarget()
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
        var session = new CampaignSession(simulation, [strongTreant]);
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
        session.RegisterParty(PartyState.Create(
            "party-fragile",
            "Fragile Party",
            "ashen_plain",
            members,
            new MoraleState(200)));
        double treantsBefore = simulation.World.Map["darkwood"].CountOf("treant");
        string expeditionId = session.StartExpedition(new ExpeditionOrder
        {
            RequestId = "request-treant",
            PartyId = "party-fragile",
            OriginRegionId = "ashen_plain",
            TargetRegionId = "darkwood",
            TargetSpeciesId = "treant",
            Route = ["ashen_plain", "darkwood"],
            Policy = ExpeditionPolicy.ObjectiveFirst,
        });

        session.AdvanceDays(10);

        Assert.Equal(ExpeditionStage.Lost, session.FindExpedition(expeditionId)?.Stage);
        Assert.Equal(ExpeditionBattleOutcome.Defeat, session.FindExpedition(expeditionId)?.BattleOutcome);
        Assert.Null(session.FindReport(expeditionId));
        Assert.Equal(treantsBefore, simulation.World.Map["darkwood"].CountOf("treant"));

        string saved = CampaignSaveSerializer.Serialize(session);
        CampaignSession resumed = CampaignSaveSerializer.Deserialize(saved).RestoreInto(
            BuildWorld(simulation.World.RandomStreams.RootSeed),
            [strongTreant]);
        Assert.Equal(saved, CampaignSaveSerializer.Serialize(resumed));
    }

    [Fact]
    public void ExpeditionTruthIsStructuredAndCombatKeepsRollEvidence()
    {
        CampaignSession session = CreateStandardCampaign(12345);
        string expeditionId = session.StartExpedition(StandardOrder());
        session.AdvanceDays(3);

        Assert.Null(typeof(ExpeditionTruthEvent).GetProperty("Text"));
        Assert.All(session.Events, entry =>
        {
            Assert.True(entry.Sequence > 0);
            Assert.NotNull(entry.Subject);
            Assert.NotNull(entry.Metrics);
            Assert.Equal(expeditionId, entry.Subject.ExpeditionId);
        });

        BattleResult battle = Assert.IsType<BattleResult>(session.FindExpedition(expeditionId)?.Battle);
        AttackResolvedEvent[] attacks = battle.Events.OfType<AttackResolvedEvent>().ToArray();
        Assert.NotEmpty(attacks);
        Assert.All(attacks, attack =>
        {
            Assert.InRange(attack.HitRoll, 1, 20);
            Assert.True(attack.Penetrations >= 0);
            Assert.True(attack.Damage >= 0);
            Assert.True(attack.TargetHpAfter <= attack.TargetHpBefore);
        });
    }

    [Fact]
    public void ExistingDownedMemberIsNotCountedAsANewCasualty()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(6060);
        IReadOnlyList<MonsterDefinition> monsters = MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory);
        IReadOnlyList<AdventurerDefinition> adventurers = MasterLoader.LoadAdventurers(TestWorldFactory.DataDirectory);
        var session = new CampaignSession(simulation, monsters);
        CombatProfile satoru = CombatProfileFactory.Create(adventurers.Single(item => item.Id == "adv_0001"));
        CombatProfile gordon = CombatProfileFactory.Create(adventurers.Single(item => item.Id == "adv_0004"));
        var members = new CombatantState?[PartyState.FormationSize];
        members[0] = CombatantState.Create("party-alpha:satoru", satoru);
        members[3] = new CombatantState("party-alpha:gordon", gordon, gordon.MaxHp, currentHp: 0);
        session.RegisterParty(PartyState.Create("party-alpha", "Alpha Party", "ashen_plain", members));
        string expeditionId = session.StartExpedition(StandardOrder());

        session.AdvanceDays(5);

        ExpeditionReport report = Assert.IsType<ExpeditionReport>(session.FindReport(expeditionId));
        Assert.Equal(ExpeditionBattleOutcome.Victory, report.Outcome);
        Assert.Equal(0, report.Casualties);
    }

    [Fact]
    public void ExistingPopulationWithoutSupportedCombatFormIsReportedHonestly()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(7070);
        var unsupported = new MonsterDefinition
        {
            Id = "equipped_hare",
            Name = "Equipped Hare",
            SpeciesId = "horned_hare",
            Threat = 1,
            WeaponId = "missing_weapon_master",
            Stats = new CombatAttributesDefinition
            {
                Vitality = 2,
                Mental = 1,
                Strength = 5,
                Agility = 9,
                Intelligence = 0,
                Constitution = 2,
            },
            NaturalAttack = new NaturalAttackDefinition { DamageDice = "1d4+1", Pv = 4 },
        };
        var session = CreateStandardCampaign(simulation, [unsupported]);
        double before = simulation.World.Map["mossgrave"].CountOf("horned_hare");
        string expeditionId = session.StartExpedition(StandardOrder());

        session.AdvanceDays(3);

        ExpeditionRuntimeState returning = Assert.IsType<ExpeditionRuntimeState>(
            session.FindExpedition(expeditionId));
        Assert.Equal(ExpeditionBattleOutcome.NoEncounter, returning.BattleOutcome);
        Assert.Contains(
            session.Events,
            entry => entry.Kind == ExpeditionEventKind.Encountered &&
                     entry.Cause == ExpeditionEventCause.CombatFormUnavailable);
        Assert.Equal(before, simulation.World.Map["mossgrave"].CountOf("horned_hare"));

        string saved = CampaignSaveSerializer.Serialize(session);
        CampaignSession resumed = CampaignSaveSerializer.Deserialize(saved).RestoreInto(
            BuildWorld(simulation.World.RandomStreams.RootSeed),
            [unsupported]);
        Assert.Equal(saved, CampaignSaveSerializer.Serialize(resumed));
    }

    [Fact]
    public void RestoreRejectsPartyAndActiveExpeditionDisagreement()
    {
        CampaignSession session = CreateStandardCampaign(8080);
        _ = session.StartExpedition(StandardOrder());
        session.AdvanceDays(1);
        CampaignSave captured = CampaignSave.Capture(session);
        PartyState[] corruptedParties = captured.Parties
            .Select(party => party with { ActiveExpeditionId = null })
            .ToArray();
        CampaignSave corrupted = captured with { Parties = corruptedParties };

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            BuildWorld(captured.Simulation.RootSeed),
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory)));
    }

    [Fact]
    public void InvalidPolicyIsRejectedBeforeTheCampaignChanges()
    {
        CampaignSession session = CreateStandardCampaign(8081);
        ExpeditionOrder invalid = StandardOrder() with
        {
            Policy = (ExpeditionPolicy)int.MaxValue,
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => session.StartExpedition(invalid));

        Assert.Empty(session.Expeditions);
        Assert.Empty(session.Events);
        Assert.Null(session.FindParty("party-alpha")?.ActiveExpeditionId);
    }

    [Fact]
    public void RestoreRejectsAnActivePartyWithNoLivingMembers()
    {
        CampaignSession session = CreateStandardCampaign(8082);
        _ = session.StartExpedition(StandardOrder());
        session.AdvanceDays(1);
        CampaignSave captured = CampaignSave.Capture(session);
        PartyState active = Assert.Single(captured.Parties);
        CombatantState?[] downedMembers = active.Members
            .Select(member => member is null
                ? null
                : new CombatantState(
                    member.CombatantId,
                    member.Profile,
                    member.MaxHp,
                    currentHp: 0))
            .ToArray();
        CampaignSave corrupted = captured with
        {
            Parties = [active with { Members = downedMembers }],
        };

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            BuildWorld(captured.Simulation.RootSeed),
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory)));
    }

    [Fact]
    public void RestoreRejectsAVictoryWithoutItsBattleEvidence()
    {
        CampaignSession session = CreateStandardCampaign(8083);
        _ = session.StartExpedition(StandardOrder());
        session.AdvanceDays(5);
        CampaignSave captured = CampaignSave.Capture(session);
        ExpeditionRuntimeState completed = Assert.Single(captured.Expeditions);
        CampaignSave corrupted = captured with
        {
            Expeditions = [completed with { Battle = null }],
        };
        WorldState initializedWorld = BuildWorld(captured.Simulation.RootSeed);
        double populationBefore = initializedWorld.Map["mossgrave"].CountOf("horned_hare");

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            initializedWorld,
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory)));
        Assert.Equal(
            populationBefore,
            initializedWorld.Map["mossgrave"].CountOf("horned_hare"),
            precision: 8);
    }

    [Fact]
    public void RestoreRejectsBattleEvidenceWithNoCombatants()
    {
        CampaignSession session = CreateStandardCampaign(8085);
        _ = session.StartExpedition(StandardOrder());
        session.AdvanceDays(5);
        CampaignSave captured = CampaignSave.Capture(session);
        ExpeditionRuntimeState completed = Assert.Single(captured.Expeditions);
        BattleResult battle = Assert.IsType<BattleResult>(completed.Battle);
        CampaignSave corrupted = captured with
        {
            Expeditions = [completed with { Battle = battle with { Combatants = [] } }],
        };

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            BuildWorld(captured.Simulation.RootSeed),
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory)));
    }

    [Fact]
    public void RestoreRejectsVictoryBiomassThatDisagreesWithTheWorld()
    {
        CampaignSession session = CreateStandardCampaign(8086);
        _ = session.StartExpedition(StandardOrder());
        session.AdvanceDays(5);
        CampaignSave captured = CampaignSave.Capture(session);
        ExpeditionRuntimeState completed = Assert.Single(captured.Expeditions);
        ExpeditionReport report = Assert.Single(captured.Reports);
        CampaignSave corrupted = captured with
        {
            Expeditions = [completed with { BiomassReturned = 0.0 }],
            Reports = [report with { BiomassReturned = 0.0 }],
        };

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            BuildWorld(captured.Simulation.RootSeed),
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory)));
    }

    [Fact]
    public void RestoreRejectsAnImpossibleStructuredEncounterEvent()
    {
        CampaignSession session = CreateStandardCampaign(8087);
        _ = session.StartExpedition(StandardOrder());
        session.AdvanceDays(3);
        CampaignSave captured = CampaignSave.Capture(session);
        ExpeditionTruthEvent encounter = Assert.Single(captured.Events, entry =>
            entry.Kind == ExpeditionEventKind.Encountered &&
            entry.Cause == ExpeditionEventCause.TargetPopulationPresent);
        ExpeditionTruthEvent[] corruptedEvents = captured.Events
            .Select(entry => entry.Sequence == encounter.Sequence
                ? entry with { Subject = entry.Subject with { MonsterId = null } }
                : entry)
            .ToArray();
        CampaignSave corrupted = captured with { Events = corruptedEvents };

        Assert.Throws<InvalidDataException>(() => corrupted.RestoreInto(
            BuildWorld(captured.Simulation.RootSeed),
            MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory)));
    }

    [Fact]
    public void SessionOwnsAnImmutableSnapshotOfTheMonsterCatalog()
    {
        var skills = new List<string>();
        var mutableMonster = new MonsterDefinition
        {
            Id = "mutable_hare",
            Name = "Mutable Hare",
            SpeciesId = "horned_hare",
            Threat = 1,
            Stats = new CombatAttributesDefinition
            {
                Vitality = 1,
                Mental = 1,
                Strength = 1,
                Agility = 1,
                Intelligence = 0,
                Constitution = 1,
            },
            NaturalAttack = new NaturalAttackDefinition
            {
                DamageDice = "1d1",
                Pv = 0,
            },
            SkillIds = skills,
        };
        CampaignSession session = CreateStandardCampaign(
            TestWorldFactory.CreateSimulation(8084),
            [mutableMonster]);
        string fingerprint = session.MonsterCatalogFingerprint;

        skills.Add("added_after_construction");
        string expeditionId = session.StartExpedition(StandardOrder());
        session.AdvanceDays(3);

        Assert.Equal(fingerprint, session.MonsterCatalogFingerprint);
        Assert.Equal(
            ExpeditionBattleOutcome.Victory,
            session.FindExpedition(expeditionId)?.BattleOutcome);
    }

    [Fact]
    public void RestoreRejectsADifferentMonsterCatalog()
    {
        CampaignSession session = CreateStandardCampaign(8181);
        session.Simulation.AdvanceDays(CampaignClock.DaysPerSeason);
        CampaignSave captured = CampaignSave.Capture(session);
        MonsterDefinition[] incompleteCatalog = MasterLoader
            .LoadMonsters(TestWorldFactory.DataDirectory)
            .Skip(1)
            .ToArray();
        WorldState initializedWorld = BuildWorld(captured.Simulation.RootSeed);
        long clockBefore = initializedWorld.Clock.TotalTicks;

        Assert.Throws<InvalidDataException>(() => captured.RestoreInto(
            initializedWorld,
            incompleteCatalog));
        Assert.Equal(clockBefore, initializedWorld.Clock.TotalTicks);
    }

    [Fact]
    public void ExpeditionRequiresTravelAndPublishedStateIsDefensiveCopy()
    {
        CampaignSession session = CreateStandardCampaign(9090);
        ExpeditionOrder sameRegion = StandardOrder() with
        {
            TargetRegionId = "ashen_plain",
            Route = ["ashen_plain"],
        };
        Assert.Throws<ArgumentException>(() => session.StartExpedition(sameRegion));

        PartyState published = Assert.IsType<PartyState>(session.FindParty("party-alpha"));
        CombatantState publishedMember = Assert.IsType<CombatantState>(published.Members[0]);
        publishedMember.CurrentHp = 0;

        Assert.True(session.FindParty("party-alpha")!.Members[0]!.IsAlive);
    }

    private static CampaignSession CreateStandardCampaign(int seed) =>
        CreateStandardCampaign(TestWorldFactory.CreateSimulation(seed));

    private static CampaignSession CreateStandardCampaign(Simulation simulation)
    {
        IReadOnlyList<MonsterDefinition> monsters = MasterLoader.LoadMonsters(TestWorldFactory.DataDirectory);
        return CreateStandardCampaign(simulation, monsters);
    }

    private static CampaignSession CreateStandardCampaign(
        Simulation simulation,
        IReadOnlyList<MonsterDefinition> monsters)
    {
        IReadOnlyList<AdventurerDefinition> adventurers = MasterLoader.LoadAdventurers(TestWorldFactory.DataDirectory);
        var session = new CampaignSession(simulation, monsters);
        var members = new CombatantState?[PartyState.FormationSize];
        members[0] = CombatantState.Create(
            "party-alpha:satoru",
            CombatProfileFactory.Create(adventurers.Single(item => item.Id == "adv_0001")));
        members[3] = CombatantState.Create(
            "party-alpha:gordon",
            CombatProfileFactory.Create(adventurers.Single(item => item.Id == "adv_0004")));
        session.RegisterParty(PartyState.Create(
            "party-alpha",
            "Alpha Party",
            "ashen_plain",
            members));
        return session;
    }

    private static ExpeditionOrder StandardOrder() => new()
    {
        RequestId = "request-horned-hare",
        PartyId = "party-alpha",
        OriginRegionId = "ashen_plain",
        TargetRegionId = "mossgrave",
        TargetSpeciesId = "horned_hare",
        Route = ["ashen_plain", "darkwood", "mossgrave"],
        Policy = ExpeditionPolicy.SurvivalFirst,
    };

    private static WorldState BuildWorld(int seed)
    {
        var warnings = new List<string>();
        WorldState world = MasterLoader.BuildWorld(TestWorldFactory.DataDirectory, seed, warnings.Add);
        Assert.Empty(warnings);
        return world;
    }

    private static void AssertMassEqual(double expected, double actual)
    {
        double tolerance = Math.Max(1e-7, expected * 1e-12);
        Assert.InRange(Math.Abs(actual - expected), 0.0, tolerance);
    }
}
