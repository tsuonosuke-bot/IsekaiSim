using System.Text.Json;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;

namespace IsekaiSim.Tests;

public sealed class AirpgCombatCompatibilityTests
{
    [Fact]
    public void PartyMoraleClampsOnlyAfterSummingRawMemberSan()
    {
        CombatProfile noSan = CreateProfile(
            "no-san",
            vitality: 1,
            strength: 0,
            agility: 0,
            constitution: 0,
            weaponPv: 0,
            damage: new Dice(1, 1),
            mental: 0);
        var members = new CombatantState?[PartyState.FormationSize];
        members[0] = CombatantState.Create("member-1", noSan);
        members[1] = CombatantState.Create("member-2", noSan);

        PartyState party = PartyState.Create("party-zero-san", "Zero SAN", "home", members);

        Assert.Equal(0, noSan.MaxMorale);
        Assert.Equal(1, party.Morale.Max);
    }

    [Theory]
    [InlineData(6, -1)]
    [InlineData(7, -1)]
    [InlineData(8, 0)]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    [InlineData(12, 2)]
    public void ModifierUsesAirpgFloorFormula(int stat, int expected)
    {
        Assert.Equal(expected, QudCombatRules.Modifier(stat));
    }

    [Fact]
    public void CombatProfileUsesAirpgHpDvAndPvFormulas()
    {
        var profile = new CombatProfile(
            Id: "satoru",
            Vitality: 11,
            Mental: 12,
            Strength: 10,
            Agility: 10,
            Intelligence: 8,
            Constitution: 7,
            DamageDice: new Dice(1, 3),
            WeaponBasePv: 3,
            MaxStatBonus: 6,
            DvBonus: 1,
            ToHitBonus: 1);

        Assert.Equal(72, profile.MaxHp);
        Assert.Equal(120, profile.MaxMorale);
        Assert.Equal(-1, profile.Av);
        Assert.Equal(2, profile.Mav);
        Assert.Equal(8, profile.Dv);
        Assert.Equal(2, profile.ToHit);
        Assert.Equal(4, profile.EffectivePv);
        Assert.Equal(6, QudCombatRules.EffectivePv(
            weaponBasePv: 3,
            statModifier: 4,
            maxStatBonus: 2,
            flatBonus: 1));

        CombatProfile equipped = profile with { HpBonus = 5, SanBonus = 7 };
        Assert.Equal(77, equipped.MaxHp);
        Assert.Equal(127, equipped.MaxMorale);
    }

    [Fact]
    public void MoraleDamageUsesAirpgSinglePrecisionRounding()
    {
        var morale = new MoraleState(max: 10);

        int drained = morale.DrainFromDamage(damage: 19, partyMaxHp: 26);

        Assert.Equal(9, drained);
        Assert.Equal(1, morale.Current);
        Assert.Equal(2, morale.RestoreRate(MoraleState.VictoryRecoverRate));
        Assert.Equal(3, morale.Current);
    }

    [Theory]
    [InlineData(-10, 1)]
    [InlineData(1, 1)]
    [InlineData(7, 7)]
    [InlineData(99, 7)]
    public void ThreatUsesAirpgRankBounds(int threat, int expected) =>
        Assert.Equal(expected, QudCombatRules.ClampThreat(threat));

    [Fact]
    public void NaturalOneAlwaysMissesAndNaturalTwentyAlwaysHitsCritically()
    {
        int fumbleSeed = FindSeedForOpeningD20(QudCombatRules.FumbleRoll);
        int criticalSeed = FindSeedForOpeningD20(QudCombatRules.CriticalRoll);

        QudCombatRules.HitResult fumble = QudCombatRules.RollToHit(
            new GameRandom(fumbleSeed),
            toHitBonus: 100,
            dv: 0);
        QudCombatRules.HitResult critical = QudCombatRules.RollToHit(
            new GameRandom(criticalSeed),
            toHitBonus: -100,
            dv: 999);

        Assert.Equal(1, fumble.Roll);
        Assert.False(fumble.Hit);
        Assert.False(fumble.Critical);

        Assert.Equal(20, critical.Roll);
        Assert.True(critical.Hit);
        Assert.True(critical.Critical);
    }

    [Fact]
    public void SameSeedProducesIdenticalStructuredBattleResult()
    {
        BattleResult first = BattleResolver.Resolve(
            CreateReferenceBattle("deterministic"),
            new GameRandom(20260810));
        BattleResult second = BattleResolver.Resolve(
            CreateReferenceBattle("deterministic"),
            new GameRandom(20260810));

        Assert.Equal(Serialize(first), Serialize(second));
    }

    [Fact]
    public void SixSlotBattleRecordsRearMeleeAndRearCoverCorrections()
    {
        (BattleRequest request, BattleResult result, AttackResolvedEvent attack) =
            ResolveFirstRearTargetingBattle();

        Assert.Equal(6, request.Adventurers.Length);
        Assert.Equal(6, request.Enemies.Length);
        Assert.Equal(3, Assert.Single(
            result.Combatants,
            member => member.CombatantId == "rear-melee").Slot);
        Assert.Equal(3, Assert.Single(
            result.Combatants,
            member => member.CombatantId == "rear-target").Slot);

        CombatProfile actor = Assert.IsType<CombatantState>(request.Adventurers[3]).Profile;
        CombatProfile target = Assert.IsType<CombatantState>(request.Enemies[3]).Profile;
        Assert.Equal(actor.ToHit - BattleResolver.RearMeleeToHitPenalty,
            attack.HitTotal - attack.HitRoll);
        Assert.Equal(target.Dv + BattleResolver.RearCoverDvBonus, attack.TargetDv);

        var oversized = new CombatantState?[BattleResolver.MaxSideSize + 1];
        oversized[0] = CombatantState.Create("extra", actor);
        Assert.Throws<ArgumentException>(() => BattleResolver.Resolve(
            request with { Adventurers = oversized },
            new GameRandom(1)));
    }

    [Fact]
    public void SurvivalFirstPolicyRetreatsAtAirpgHpThresholdAndRecordsReason()
    {
        CombatProfile defender = CreateProfile(
            "defender",
            vitality: 20,
            strength: 0,
            agility: 20,
            constitution: 30,
            weaponPv: -20,
            damage: new Dice(1, 1));
        CombatProfile harmlessEnemy = CreateProfile(
            "harmless-enemy",
            vitality: 20,
            strength: 0,
            agility: 0,
            constitution: 30,
            weaponPv: -20,
            damage: new Dice(1, 1));

        var safe = new CombatantState("safe", defender, maxHp: 100, currentHp: 51);
        var threshold = new CombatantState("threshold", defender, maxHp: 100, currentHp: 50);
        var endangeredMember = new CombatantState("endangered", defender, maxHp: 100, currentHp: 25);
        var healthyMember = new CombatantState("healthy", defender, maxHp: 100, currentHp: 100);
        Assert.False(BattleResolver.ShouldSurvivalFirstRetreat([safe]));
        Assert.True(BattleResolver.ShouldSurvivalFirstRetreat([threshold]));
        Assert.True(BattleResolver.ShouldSurvivalFirstRetreat([endangeredMember, healthyMember]));

        var request = new BattleRequest(
            "survival-retreat",
            [new CombatantState("party-member", defender, maxHp: 100, currentHp: 25)],
            [new CombatantState("enemy", harmlessEnemy, maxHp: 100, currentHp: 100)],
            new MoraleState(max: 100),
            ExpeditionPolicy.SurvivalFirst);

        BattleResult result = BattleResolver.Resolve(request, new GameRandom(17));

        Assert.Equal(BattleOutcome.AdventurersRetreated, result.Outcome);
        Assert.Equal(RetreatReason.SurvivalPolicy, result.RetreatReason);
        BattleEndedEvent ended = Assert.Single(result.Events.OfType<BattleEndedEvent>());
        Assert.Equal(RetreatReason.SurvivalPolicy, ended.RetreatReason);
    }

    [Fact]
    public void AnotherPartysCombatConsumptionDoesNotChangeThisPartysBattle()
    {
        var baselineStreams = new RandomStreams(24680);
        var perturbedStreams = new RandomStreams(24680);

        for (int i = 0; i < 1_000; i++)
            perturbedStreams.PartyCombat("beta").NextDouble();

        BattleResult baseline = BattleResolver.Resolve(
            CreateReferenceBattle("alpha-battle"),
            baselineStreams.PartyCombat("alpha"));
        BattleResult afterOtherParty = BattleResolver.Resolve(
            CreateReferenceBattle("alpha-battle"),
            perturbedStreams.PartyCombat("alpha"));

        Assert.Equal(Serialize(baseline), Serialize(afterOtherParty));
        Assert.Equal(
            baselineStreams.PartyCombat("alpha").CaptureState(),
            perturbedStreams.PartyCombat("alpha").CaptureState());
        Assert.NotEqual(
            baselineStreams.PartyCombat("beta").CaptureState(),
            perturbedStreams.PartyCombat("beta").CaptureState());
    }

    [Fact]
    public void ActionLimitIsAnAirpgStalemateRetreat()
    {
        CombatProfile harmless = CreateProfile(
            "harmless",
            vitality: 10_000,
            strength: 0,
            agility: 40,
            constitution: 40,
            weaponPv: -100,
            damage: new Dice(1, 1));
        var request = new BattleRequest(
            "stalemate",
            [CombatantState.Create("adventurer", harmless)],
            [CombatantState.Create("enemy", harmless)],
            new MoraleState(100),
            ExpeditionPolicy.ObjectiveFirst);

        BattleResult result = BattleResolver.Resolve(request, new GameRandom(8080));

        Assert.Equal(BattleResolver.MaxActions, result.Actions);
        Assert.Equal(BattleOutcome.AdventurersRetreated, result.Outcome);
        Assert.Equal(RetreatReason.BattleStalemate, result.RetreatReason);
    }

    [Fact]
    public void TargetSelectionWeightsTheSofterMemberWithinTheChosenRow()
    {
        CombatProfile attacker = CreateProfile(
            "attacker",
            vitality: 100,
            strength: 40,
            agility: 100,
            constitution: 20,
            weaponPv: 20,
            damage: new Dice(1, 1));
        CombatProfile soft = CreateProfile(
            "soft",
            vitality: 100,
            strength: 0,
            agility: 0,
            constitution: 0,
            weaponPv: -100,
            damage: new Dice(1, 1));
        CombatProfile hard = CreateProfile(
            "hard",
            vitality: 100,
            strength: 0,
            agility: 40,
            constitution: 40,
            weaponPv: -100,
            damage: new Dice(1, 1));
        int softTargets = 0;

        for (int seed = 0; seed < 200; seed++)
        {
            var request = new BattleRequest(
                $"weighted-{seed}",
                [CombatantState.Create("attacker", attacker)],
                [CombatantState.Create("soft", soft), CombatantState.Create("hard", hard)],
                new MoraleState(100),
                ExpeditionPolicy.ObjectiveFirst);
            BattleResult result = BattleResolver.Resolve(request, new GameRandom(seed));
            AttackResolvedEvent first = Assert.IsType<AttackResolvedEvent>(
                result.Events.First(entry => entry is AttackResolvedEvent));
            if (first.TargetId == "soft")
                softTargets++;
        }

        Assert.True(softTargets >= 140, $"Soft target was selected only {softTargets}/200 times.");
    }

    [Fact]
    public void PartyStreamNamesRejectTheSeparatorThatCouldAliasDomains()
    {
        var streams = new RandomStreams(1);

        Assert.Throws<ArgumentException>(() => streams.Party("alpha:combat"));
        Assert.Throws<ArgumentException>(() => streams.PartyCombat("alpha:encounter"));
        Assert.Throws<ArgumentException>(() => streams.PartyEncounter("alpha:combat"));
    }

    private static BattleRequest CreateReferenceBattle(string battleId)
    {
        CombatProfile sword = CreateProfile(
            "sword",
            vitality: 12,
            strength: 16,
            agility: 12,
            constitution: 12,
            weaponPv: 5,
            damage: new Dice(2, 6));
        CombatProfile bow = CreateProfile(
            "bow",
            vitality: 10,
            strength: 12,
            agility: 16,
            constitution: 10,
            weaponPv: 4,
            damage: new Dice(1, 8),
            ranged: true);
        CombatProfile monster = CreateProfile(
            "monster",
            vitality: 8,
            strength: 10,
            agility: 10,
            constitution: 8,
            weaponPv: 3,
            damage: new Dice(1, 4));

        return new BattleRequest(
            battleId,
            [
                CombatantState.Create("fighter", sword),
                null,
                null,
                CombatantState.Create("archer", bow),
                null,
                null,
            ],
            [
                CombatantState.Create("monster-front", monster),
                CombatantState.Create("monster-second", monster),
                null,
                null,
                null,
                null,
            ],
            new MoraleState(max: 120),
            ExpeditionPolicy.ObjectiveFirst);
    }

    private static (BattleRequest Request, BattleResult Result, AttackResolvedEvent Attack)
        ResolveFirstRearTargetingBattle()
    {
        for (int seed = 0; seed < 10_000; seed++)
        {
            BattleRequest request = CreateRearCorrectionBattle();
            BattleResult result = BattleResolver.Resolve(request, new GameRandom(seed));
            AttackResolvedEvent? attack = result.Events
                .OfType<AttackResolvedEvent>()
                .FirstOrDefault(entry =>
                    entry.ActorId == "rear-melee"
                    && entry.TargetId == "rear-target");
            if (attack is not null && attack.ActionIndex == 1)
                return (request, result, attack);
        }

        throw new InvalidOperationException("No deterministic seed exercised rear targeting.");
    }

    private static BattleRequest CreateRearCorrectionBattle()
    {
        CombatProfile rearMelee = CreateProfile(
            "rear-melee-profile",
            vitality: 10,
            strength: 40,
            agility: 40,
            constitution: 10,
            weaponPv: 100,
            damage: new Dice(1, 1, 50));
        CombatProfile target = CreateProfile(
            "target-profile",
            vitality: 1,
            strength: 0,
            agility: 0,
            constitution: 1,
            weaponPv: -20,
            damage: new Dice(1, 1));

        return new BattleRequest(
            "rear-corrections",
            [
                null,
                null,
                null,
                CombatantState.Create("rear-melee", rearMelee),
                null,
                null,
            ],
            [
                CombatantState.Create("front-target", target),
                null,
                null,
                CombatantState.Create("rear-target", target),
                null,
                null,
            ],
            new MoraleState(max: 100),
            ExpeditionPolicy.ObjectiveFirst);
    }

    private static CombatProfile CreateProfile(
        string id,
        int vitality,
        int strength,
        int agility,
        int constitution,
        int weaponPv,
        Dice damage,
        bool ranged = false,
        int mental = 10) => new(
            Id: id,
            Vitality: vitality,
            Mental: mental,
            Strength: strength,
            Agility: agility,
            Intelligence: 8,
            Constitution: constitution,
            DamageDice: damage,
            WeaponBasePv: weaponPv,
            MaxStatBonus: 0,
            IsRanged: ranged,
            Threat: 1);

    private static int FindSeedForOpeningD20(int expectedRoll)
    {
        for (int seed = -10_000; seed <= 10_000; seed++)
        {
            var random = new GameRandom(seed);
            if (random.Range(1, QudCombatRules.HitDie + 1) == expectedRoll)
                return seed;
        }

        throw new InvalidOperationException($"No deterministic seed produced d20={expectedRoll}.");
    }

    private static string Serialize(BattleResult result) => JsonSerializer.Serialize(result);
}
