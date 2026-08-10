using IsekaiSim.Cli.Data;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Expeditions;

namespace IsekaiSim.Cli.Render;

/// <summary>構造化された遠征・戦闘結果を日本語へ変換する最小試遊。</summary>
public static class ExpeditionDemo
{
    public static void Run(WorldState world, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);

        IReadOnlyList<MonsterDefinition> monsters = MasterLoader.LoadMonsters(dataDirectory);
        IReadOnlyList<AdventurerDefinition> adventurers = MasterLoader.LoadAdventurers(dataDirectory);
        var session = new CampaignSession(new Simulation(world), monsters);
        var formation = new CombatantState?[PartyState.FormationSize];
        AdventurerDefinition satoru = adventurers.Single(item => item.Id == "adv_0001");
        AdventurerDefinition gordon = adventurers.Single(item => item.Id == "adv_0004");
        formation[0] = CombatantState.Create(
            "party-alpha:satoru",
            CombatProfileFactory.Create(satoru));
        formation[3] = CombatantState.Create(
            "party-alpha:gordon",
            CombatProfileFactory.Create(gordon));
        session.RegisterParty(PartyState.Create(
            "party-alpha",
            "アルファ隊",
            "ashen_plain",
            formation));

        var order = new ExpeditionOrder
        {
            RequestId = "request-horned-hare",
            PartyId = "party-alpha",
            OriginRegionId = "ashen_plain",
            TargetRegionId = "mossgrave",
            TargetSpeciesId = "horned_hare",
            Route = ["ashen_plain", "darkwood", "mossgrave"],
            Policy = ExpeditionPolicy.SurvivalFirst,
        };

        double massBefore = world.Map.TotalMass;
        double populationBefore = world.Map[order.TargetRegionId].CountOf(order.TargetSpeciesId);
        string expeditionId = session.StartExpedition(order);

        var regionNames = world.Map.Regions.ToDictionary(region => region.Id, region => region.Name);
        var profileNames = monsters.ToDictionary(monster => monster.Id, monster => monster.Name, StringComparer.Ordinal);
        foreach (AdventurerDefinition adventurer in adventurers)
            profileNames[adventurer.Id] = adventurer.Name;

        Console.WriteLine();
        Console.WriteLine("  異世界シミュレーター — 最小遠征");
        Console.WriteLine($"  seed={world.RandomStreams.RootSeed}  方針=生存優先");
        Console.WriteLine("  編成: [前衛] サトル / [後衛] ゴードン");
        Console.WriteLine($"  依頼: {regionNames[order.TargetRegionId]}で角兎を1体討伐");
        Console.WriteLine($"  経路: {string.Join(" → ", order.Route.Select(id => regionNames[id]))}");
        Console.WriteLine();

        int renderedEventCount = 0;
        while (session.FindExpedition(expeditionId)?.Stage is
               ExpeditionStage.Outbound or ExpeditionStage.Searching or ExpeditionStage.Returning)
        {
            session.AdvanceDays(1);
            foreach (ExpeditionTruthEvent entry in session.Events.Skip(renderedEventCount))
                RenderEvent(entry, session, regionNames, profileNames);
            renderedEventCount = session.Events.Count;
        }

        ExpeditionRuntimeState expedition = session.FindExpedition(expeditionId)
            ?? throw new InvalidOperationException("遠征状態が失われました。");
        ExpeditionReport? report = session.FindReport(expeditionId);
        Console.WriteLine();
        if (report is null)
        {
            Console.WriteLine("  報告: 帰還者なし（報告書は生成されません）");
        }
        else
        {
            Console.WriteLine("  帰還報告（帰還後に開示）");
            Console.WriteLine($"    結果       : {OutcomeName(report.Outcome)}");
            Console.WriteLine($"    討伐数     : {report.DefeatedCount:N0}");
            Console.WriteLine($"    戦闘       : {report.Rounds}ラウンド / 戦闘不能 {report.Casualties}名");
            Console.WriteLine($"    所要日数   : {report.ReturnedDay - report.DepartedDay}日");
        }

        PartyState party = session.FindParty(order.PartyId)
            ?? throw new InvalidOperationException("パーティー状態が失われました。");
        Console.WriteLine(expedition.Stage == ExpeditionStage.Lost ? "  消息途絶時の最終状態" : "  帰還時状態");
        foreach (CombatantState member in party.Members.OfType<CombatantState>())
        {
            string name = profileNames.GetValueOrDefault(member.Profile.Id, member.Profile.Id);
            Console.WriteLine($"    {name,-8}: HP {member.CurrentHp}/{member.MaxHp}");
        }
        Console.WriteLine($"    士気       : {party.Morale.Current}/{party.Morale.Max}");

        double populationAfter = world.Map[order.TargetRegionId].CountOf(order.TargetSpeciesId);
        double massAfter = world.Map.TotalMass;
        Console.WriteLine("  世界への反映");
        Console.WriteLine($"    角兎個体数 : {populationBefore:N0} → {populationAfter:N0}");
        Console.WriteLine($"    総物質差   : {massAfter - massBefore:+0.000000;-0.000000;0.000000} t");
        Console.WriteLine($"    最終段階   : {expedition.Stage}");
        Console.WriteLine();
    }

    private static void RenderEvent(
        ExpeditionTruthEvent entry,
        CampaignSession session,
        IReadOnlyDictionary<string, string> regionNames,
        IReadOnlyDictionary<string, string> profileNames)
    {
        string prefix = $"  {entry.Day,2}日目";
        switch (entry.Kind)
        {
            case ExpeditionEventKind.Travelled:
            {
                ExpeditionRuntimeState expedition = session.FindExpedition(entry.Subject.ExpeditionId)
                    ?? throw new InvalidOperationException("遠征状態が失われました。");
                int leg = entry.Metrics.RouteLegIndex ?? 0;
                int fromIndex = entry.Cause == ExpeditionEventCause.ReturnRouteTraversal
                    ? Math.Min(leg + 1, expedition.Order.Route.Length - 1)
                    : Math.Max(0, leg - 1);
                string from = regionNames[expedition.Order.Route[fromIndex]];
                string to = regionNames[entry.Subject.RegionId!];
                Console.WriteLine($"{prefix}  移動: {from} → {to}");
                break;
            }
            case ExpeditionEventKind.Arrived:
                Console.WriteLine($"{prefix}  到着: {regionNames[entry.Subject.RegionId!]}（翌日探索）");
                break;
            case ExpeditionEventKind.Encountered:
                Console.WriteLine($"{prefix}  {EncounterDescription(entry, profileNames)}");
                break;
            case ExpeditionEventKind.BattleResolved:
                RenderBattle(prefix, session.FindExpedition(entry.Subject.ExpeditionId)?.Battle, profileNames);
                break;
            case ExpeditionEventKind.MoraleChanged:
                Console.WriteLine(
                    $"{prefix}  士気回復: +{entry.Metrics.MoraleDelta} " +
                    $"({entry.Metrics.MoraleCurrent}/{entry.Metrics.MoraleMaximum})");
                break;
            case ExpeditionEventKind.ReturnStarted:
                Console.WriteLine($"{prefix}  帰路へ: {OutcomeName(session.FindExpedition(entry.Subject.ExpeditionId)!.BattleOutcome)}");
                break;
            case ExpeditionEventKind.Returned:
                Console.WriteLine($"{prefix}  帰還: 報告書を受領");
                break;
            case ExpeditionEventKind.PartyLost:
                Console.WriteLine($"{prefix}  消息途絶: 帰還報告なし");
                break;
        }
    }

    private static string EncounterDescription(
        ExpeditionTruthEvent entry,
        IReadOnlyDictionary<string, string> profileNames) => entry.Cause switch
    {
        ExpeditionEventCause.TargetPopulationPresent =>
            $"遭遇: {profileNames[entry.Subject.MonsterId!]} × {entry.Metrics.IndividualCount:N0}",
        ExpeditionEventCause.CombatFormUnavailable =>
            "探索: 対象個体群は存在するが、戦闘形態は未対応",
        _ => "探索: 対象を発見できず",
    };

    private static void RenderBattle(
        string prefix,
        BattleResult? battle,
        IReadOnlyDictionary<string, string> profileNames)
    {
        if (battle is null)
            return;

        Console.WriteLine($"{prefix}  戦闘: {OutcomeName(ToExpeditionOutcome(battle))} " +
                          $"({battle.Rounds}R / {battle.Actions}行動)");
        Dictionary<string, string> combatantNames = battle.Combatants.ToDictionary(
            combatant => combatant.CombatantId,
            combatant => profileNames.GetValueOrDefault(combatant.ProfileId, combatant.ProfileId),
            StringComparer.Ordinal);
        foreach (AttackResolvedEvent attack in battle.Events.OfType<AttackResolvedEvent>())
        {
            string actor = combatantNames[attack.ActorId];
            string target = combatantNames[attack.TargetId];
            string hit = attack.Hit ? (attack.Critical ? "会心" : "命中") : "回避";
            Console.WriteLine(
                $"           R{attack.Round} #{attack.ActionIndex}: {actor} → {target} " +
                $"d20={attack.HitRoll} 合計{attack.HitTotal}/DV{attack.TargetDv} {hit}; " +
                $"PV{attack.Pv}/AV{attack.TargetAv} 貫通{attack.Penetrations} " +
                $"損傷{attack.Damage} HP{attack.TargetHpBefore}→{attack.TargetHpAfter}");
        }
    }

    private static ExpeditionBattleOutcome ToExpeditionOutcome(BattleResult battle) => battle.Outcome switch
    {
        BattleOutcome.AdventurersWon => ExpeditionBattleOutcome.Victory,
        BattleOutcome.EnemiesWon => ExpeditionBattleOutcome.Defeat,
        BattleOutcome.AdventurersRetreated when battle.RetreatReason == RetreatReason.BattleStalemate =>
            ExpeditionBattleOutcome.Stalemate,
        BattleOutcome.AdventurersRetreated => ExpeditionBattleOutcome.Retreated,
        _ => throw new ArgumentOutOfRangeException(nameof(battle), battle.Outcome, null),
    };

    private static string OutcomeName(ExpeditionBattleOutcome outcome) => outcome switch
    {
        ExpeditionBattleOutcome.Victory => "勝利",
        ExpeditionBattleOutcome.Retreated => "撤退",
        ExpeditionBattleOutcome.Defeat => "敗北",
        ExpeditionBattleOutcome.Stalemate => "膠着",
        ExpeditionBattleOutcome.NoEncounter => "対象なし",
        _ => "進行中",
    };
}
