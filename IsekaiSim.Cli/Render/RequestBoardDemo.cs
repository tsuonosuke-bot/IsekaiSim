using IsekaiSim.Cli.Data;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Guild;

namespace IsekaiSim.Cli.Render;

/// <summary>依頼板だけを操作し、自律する冒険者と世界を観察する最小試遊。</summary>
public static class RequestBoardDemo
{
    private const string TargetRegionId = "mossgrave";
    private const string TargetSpeciesId = "horned_hare";
    private const int PrototypeStartDay = 82;

    public static int Run(
        WorldState world,
        string dataDirectory,
        bool automatic,
        TextReader? input = null,
        TextWriter? output = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        input ??= Console.In;
        output ??= Console.Out;

        IReadOnlyList<MonsterDefinition> monsters = MasterLoader.LoadMonsters(dataDirectory);
        IReadOnlyList<AdventurerDefinition> adventurers = MasterLoader.LoadAdventurers(dataDirectory);
        IGuildRequestBoard guild = CreateSession(world, monsters, adventurers);
        var regionNames = world.Map.Regions.ToDictionary(region => region.Id, region => region.Name);
        var speciesNames = world.Species.Values.ToDictionary(species => species.Id, species => species.Name);
        var adventurerNames = adventurers.ToDictionary(adventurer => adventurer.Id, adventurer => adventurer.Name);

        PrintIntroduction(output, guild);
        int renderedEvents = guild.Events.Count;
        bool boardPublished = false;
        try
        {
            if (automatic)
            {
                output.WriteLine("  自動デモ条件");
                PostAndPrint(output, guild, new PostRequestCommand
                {
                    Kind = GuildRequestKind.Cull,
                    TargetRegionId = TargetRegionId,
                    TargetSpeciesId = TargetSpeciesId,
                    Reward = 14,
                    DeadlineDays = 10,
                }, speciesNames);
                PostAndPrint(output, guild, new PostRequestCommand
                {
                    Kind = GuildRequestKind.Survey,
                    TargetRegionId = TargetRegionId,
                    TargetSpeciesId = TargetSpeciesId,
                    Reward = 8,
                    DeadlineDays = 5,
                }, speciesNames);
            }
            else
            {
                PostRequestCommand? first = ReadRequest(input, output, slot: 1, guild.Treasury);
                if (first is not null)
                {
                    string firstId = PostAndPrint(output, guild, first, speciesNames);
                    PrintBoardPublished(output);
                    boardPublished = true;
                    guild.ReviewBoard();
                    RenderNewEvents(
                        output,
                        guild,
                        ref renderedEvents,
                        regionNames,
                        speciesNames,
                        adventurerNames);

                    if (guild.FindRequest(firstId)?.Status == GuildRequestStatus.Accepted)
                    {
                        output.WriteLine();
                        output.WriteLine("  一件目の帰還報告を待ちます。報告を読んでから次の掲示を決めます。");
                        while (guild.FindRequest(firstId)?.Status == GuildRequestStatus.Accepted)
                        {
                            guild.AdvanceDays(1);
                            RenderNewEvents(
                                output,
                                guild,
                                ref renderedEvents,
                                regionNames,
                                speciesNames,
                                adventurerNames);
                        }
                    }

                    output.WriteLine();
                    output.WriteLine("  一件目への返答・帰還報告を踏まえ、二件目の条件を決められます。");
                    PostRequestCommand? second = ReadRequest(input, output, slot: 2, guild.Treasury);
                    if (second is not null)
                    {
                        PostAndPrint(output, guild, second, speciesNames);
                        output.WriteLine("  ── 依頼板を更新 ──");
                        guild.ReviewBoard();
                        RenderNewEvents(
                            output,
                            guild,
                            ref renderedEvents,
                            regionNames,
                            speciesNames,
                            adventurerNames);
                    }
                }
            }
        }
        catch (EndOfStreamException)
        {
            output.WriteLine();
            output.WriteLine("  入力が終了したため、条件を推測せず試遊を終了します。");
            return 2;
        }
        catch (UserFinishedSetupException)
        {
            output.WriteLine();
            output.WriteLine("  現在の掲示内容で依頼板を公開します。");
        }

        if (guild.Board.Count == 0)
        {
            output.WriteLine("  依頼は掲示されませんでした。世界はそのまま動き続けます。");
            return 0;
        }

        if (!boardPublished)
        {
            PrintBoardPublished(output);
            renderedEvents = guild.Events.Count;
            guild.ReviewBoard();
            RenderNewEvents(
                output,
                guild,
                ref renderedEvents,
                regionNames,
                speciesNames,
                adventurerNames);
        }
        long finalDeadline = guild.Board.Max(request => request.DeadlineDay);
        while (guild.Board.Any(request => request.Status is
                   GuildRequestStatus.Posted or GuildRequestStatus.Accepted) &&
               guild.ElapsedDays <= finalDeadline + 1)
        {
            guild.AdvanceDays(1);
            RenderNewEvents(
                output,
                guild,
                ref renderedEvents,
                regionNames,
                speciesNames,
                adventurerNames);
        }

        PrintClosing(output, guild, speciesNames);
        return 0;
    }

    public static GuildSession CreateSession(
        WorldState world,
        IEnumerable<MonsterDefinition> monsters,
        IEnumerable<AdventurerDefinition> adventurers)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(adventurers);
        MonsterDefinition[] catalog = monsters.ToArray();
        AdventurerDefinition[] roster = adventurers.ToArray();
        var campaign = new CampaignSession(new Simulation(world), catalog);
        campaign.RegisterParty(AutonomousPartyPlanner.CreateParty(
            "party-alpha",
            "アルファ隊",
            "ashen_plain",
            roster));
        campaign.AdvanceDays(PrototypeStartDay);
        var profile = new AutonomousPartyProfile
        {
            PartyId = "party-alpha",
            Name = "アルファ隊",
            Doctrine = "報告を重視し、生還を優先する",
            CombatPolicy = ExpeditionPolicy.SurvivalFirst,
        };
        return new GuildSession(campaign, catalog, [profile], treasury: 30, boardCapacity: 2);
    }

    private static void PrintIntroduction(TextWriter output, IGuildRequestBoard guild)
    {
        output.WriteLine();
        output.WriteLine("  異世界ギルド — 依頼板プロトタイプ");
        output.WriteLine($"  {guild.CurrentDate} / 運営資金 {guild.Treasury}銀 / 依頼板 {guild.BoardCapacity}枠");
        output.WriteLine("  長期目標: 依頼と報告を積み重ね、魔王へ至る道を見つける");
        output.WriteLine();
        output.WriteLine("  あなたが決められること");
        output.WriteLine("    何を依頼するか / 報酬 / 完了期限");
        output.WriteLine("  あなたが決められないこと");
        output.WriteLine("    誰が受けるか / 編成 / 装備 / 経路 / 撤退 / 戦闘行動");
        output.WriteLine();
        output.WriteLine("  アルファ隊が公開している受注基準");
        output.WriteLine("    調査は7銀から。角兎討伐は報告あり14銀、情報不足なら22銀から。");
        output.WriteLine("    灰の平原から古都跡までは、調査を含め最短5日。");
        output.WriteLine("    報酬を積めば不確実性を引き受けるが、不可能な期限は受けない。");
        output.WriteLine("    調査8銀＋討伐14銀と直接討伐22銀は同額。情報か速さかを選べる。");
        output.WriteLine("    報酬は受注時に全額供託する。未受注・期限切れなら支払いはない。");
        output.WriteLine();
        output.WriteLine("  現在の認識: 苔むす古都跡の角兎個体数は不明");
    }

    private static PostRequestCommand? ReadRequest(
        TextReader input,
        TextWriter output,
        int slot,
        int treasury)
    {
        output.WriteLine();
        output.WriteLine($"  ── 依頼板 {slot}/2 ──");
        output.WriteLine("  （q: 現在の掲示内容で公開へ進む）");
        output.WriteLine("  1. 苔むす古都跡の角兎を調査する");
        output.WriteLine("  2. 苔むす古都跡の角兎を1体討伐する");
        output.WriteLine("  3. この枠を空けて公開へ進む");
        int kindChoice = ReadChoice(input, output, "  種類 > ", 1, 3);
        if (kindChoice == 3)
            return null;

        GuildRequestKind kind = kindChoice == 1 ? GuildRequestKind.Survey : GuildRequestKind.Cull;
        output.WriteLine("  報酬: 1. 8銀  2. 14銀  3. 22銀");
        int rewardChoice = ReadChoice(input, output, "  報酬 > ", 1, 3);
        int reward = rewardChoice switch { 1 => 8, 2 => 14, _ => 22 };
        if (reward > treasury)
            output.WriteLine("  ※掲示はできますが、受注時に資金が不足していれば保留されます。");

        output.WriteLine("  完了期限: 1. 5日  2. 10日  3. 15日");
        int deadlineChoice = ReadChoice(input, output, "  期限 > ", 1, 3);
        int deadline = deadlineChoice switch { 1 => 5, 2 => 10, _ => 15 };
        return new PostRequestCommand
        {
            Kind = kind,
            TargetRegionId = TargetRegionId,
            TargetSpeciesId = TargetSpeciesId,
            Reward = reward,
            DeadlineDays = deadline,
        };
    }

    private static int ReadChoice(
        TextReader input,
        TextWriter output,
        string prompt,
        int minimum,
        int maximum)
    {
        while (true)
        {
            output.Write(prompt);
            string? line = input.ReadLine();
            if (line is null)
                throw new EndOfStreamException();
            if (string.Equals(line.Trim(), "q", StringComparison.OrdinalIgnoreCase))
                throw new UserFinishedSetupException();
            if (int.TryParse(line.Trim(), out int choice) && choice >= minimum && choice <= maximum)
                return choice;
            output.WriteLine($"  {minimum}～{maximum}の番号を入力してください。");
        }
    }

    private static string PostAndPrint(
        TextWriter output,
        IGuildRequestBoard guild,
        PostRequestCommand command,
        IReadOnlyDictionary<string, string> speciesNames)
    {
        string requestId = guild.PostRequest(command);
        string kind = command.Kind == GuildRequestKind.Survey ? "個体数帯の調査" : "1体の討伐証明";
        output.WriteLine(
            $"    [{requestId[^2..]}] {speciesNames[command.TargetSpeciesId]} {kind} / " +
            $"報酬 {command.Reward}銀 / 掲示から{command.DeadlineDays}日以内");
        return requestId;
    }

    private static void PrintBoardPublished(TextWriter output)
    {
        output.WriteLine();
        output.WriteLine("  ── 依頼板を公開 ──");
        output.WriteLine("  ここから先、受注者・経路・撤退判断・戦闘行動は選べません。");
    }

    private static void RenderNewEvents(
        TextWriter output,
        IGuildRequestBoard guild,
        ref int renderedEvents,
        IReadOnlyDictionary<string, string> regionNames,
        IReadOnlyDictionary<string, string> speciesNames,
        IReadOnlyDictionary<string, string> adventurerNames)
    {
        foreach (GuildPlayerEvent entry in guild.Events.Skip(renderedEvents))
            RenderEvent(output, guild, entry, regionNames, speciesNames, adventurerNames);
        renderedEvents = guild.Events.Count;
    }

    private static void RenderEvent(
        TextWriter output,
        IGuildRequestBoard guild,
        GuildPlayerEvent entry,
        IReadOnlyDictionary<string, string> regionNames,
        IReadOnlyDictionary<string, string> speciesNames,
        IReadOnlyDictionary<string, string> adventurerNames)
    {
        GuildRequestState? request = entry.RequestId is null ? null : guild.FindRequest(entry.RequestId);
        switch (entry.Kind)
        {
            case GuildPlayerEventKind.EvaluationChanged when
                entry.DecisionCause != AutonomyDecisionCause.Accepted && request?.LastDecision is { } decision:
                output.WriteLine();
                output.WriteLine($"  {FormatDate(entry.Day)}  アルファ隊から掲示への返答");
                output.WriteLine($"    {RequestName(request, speciesNames)}: {DecisionText(request, decision)}");
                break;
            case GuildPlayerEventKind.RequestAccepted when request?.LastDecision is { } accepted:
                output.WriteLine();
                output.WriteLine($"  {FormatDate(entry.Day)}  アルファ隊が依頼を受注");
                output.WriteLine($"    {RequestName(request, speciesNames)} / 受注時供託 {request.Reward}銀");
                if (request.Kind == GuildRequestKind.Cull && accepted.HadSurveyInformation)
                {
                    output.WriteLine(
                        $"    受注理由: 帰還した調査報告により最低額が{accepted.RequiredReward}銀まで下がった");
                }
                else if (request.Kind == GuildRequestKind.Cull)
                {
                    output.WriteLine(
                        $"    受注理由: 情報不足の危険込みでも報酬が最低額{accepted.RequiredReward}銀を満たした");
                }
                else
                {
                    output.WriteLine(
                        $"    受注理由: 調査報酬が最低額{accepted.RequiredReward}銀を満たした");
                }
                output.WriteLine("    アルファ隊から提出された遠征計画");
                output.WriteLine("      編成: 前衛 サトル / 後衛 ゴードン");
                output.WriteLine("      装備: 青銅の剣 / 青銅の弓");
                output.WriteLine($"      経路: {string.Join(" → ", accepted.Route.Select(id => regionNames[id]))}");
                output.WriteLine($"      方針: {PolicyName(accepted.CombatPolicy)}");
                output.WriteLine("    ※ギルドから変更することはできません。帰還まで現地の情報は届きません。");
                break;
            case GuildPlayerEventKind.ReportReceived:
                GuildReport report = guild.Reports.Single(item => item.ReportId == entry.ReportId);
                RenderReport(output, report, speciesNames, adventurerNames);
                break;
            case GuildPlayerEventKind.RequestExpired when request is not null:
                output.WriteLine();
                output.WriteLine($"  {FormatDate(entry.Day)}  期限切れ: {RequestName(request, speciesNames)}");
                output.WriteLine("    受注者は現れず、報酬は支払われませんでした。");
                break;
            case GuildPlayerEventKind.PartyDidNotReturn when request is not null:
                output.WriteLine();
                output.WriteLine($"  {FormatDate(entry.Day)}  予定帰還日を過ぎてもアルファ隊は戻りません。");
                output.WriteLine("    帰還報告がないため、現地の認識は更新されません。");
                break;
            case GuildPlayerEventKind.SeasonChanged:
                output.WriteLine();
                output.WriteLine($"  ── {FormatDate(entry.Day)} 季節境界 ──");
                output.WriteLine("  人、魔物、植物、天候は、依頼とは別に一季ぶん変化しました。");
                output.WriteLine("  遠征の成否は帰還まで不明です。変化の原因も、現在の情報だけでは断定できません。");
                break;
        }
    }

    private static void RenderReport(
        TextWriter output,
        GuildReport report,
        IReadOnlyDictionary<string, string> speciesNames,
        IReadOnlyDictionary<string, string> adventurerNames)
    {
        output.WriteLine();
        output.WriteLine($"  {FormatDate(report.ReceivedDay)}  ── アルファ隊 帰還報告 ──");
        output.WriteLine($"    対象: {speciesNames[report.TargetSpeciesId]}");
        if (report.Outcome == GuildReportOutcome.SurveyCompleted)
        {
            output.WriteLine("    結果: 生態調査を完了");
            output.WriteLine(
                $"    推定個体数: {report.EstimatedPopulationLower:N0}～{report.EstimatedPopulationUpper:N0}体");
            output.WriteLine($"    観測日: {FormatDate(report.ObservedDay)} / 確度: 中");
            output.WriteLine("    ※これは帰還者の推定であり、現在の真値ではありません。");
        }
        else
        {
            output.WriteLine(report.Outcome == GuildReportOutcome.ObjectiveCompleted
                ? "    結果: 依頼達成"
                : "    結果: 帰還したが依頼未達成");
            if (report.DefeatedCount > 0)
            {
                output.WriteLine($"    討伐確認: {report.DefeatedCount:N0}体");
                output.WriteLine("    分かったこと: 対象が現地に存在する");
            }
            else
            {
                output.WriteLine("    分かったこと: 今回は対象を確認できなかった");
            }
            output.WriteLine("    分からないこと: 総個体数 / 増減傾向 / 一体の討伐が生態系へ与えた影響");
        }

        output.WriteLine("    帰還時の隊員状態");
        foreach (GuildMemberCondition member in report.Members)
        {
            string name = adventurerNames.GetValueOrDefault(member.ProfileId, member.ProfileId);
            output.WriteLine($"      {name}: HP {member.CurrentHp}/{member.MaximumHp}");
        }
    }

    private static void PrintClosing(
        TextWriter output,
        IGuildRequestBoard guild,
        IReadOnlyDictionary<string, string> speciesNames)
    {
        output.WriteLine();
        output.WriteLine("  ── 試遊結果 ──");
        output.WriteLine($"  日付: {guild.CurrentDate} / 未拘束資金: {guild.Treasury}銀");
        foreach (GuildRequestState request in guild.Board)
            output.WriteLine($"    {RequestName(request, speciesNames)}: {StatusName(request.Status)}");
        output.WriteLine();
        output.WriteLine("  あなたが直接決めたこと: 何を、いくらで、いつまでに依頼したか");
        output.WriteLine("  冒険者に委ねたこと: 受注、編成、装備、経路、撤退、戦闘");
        output.WriteLine("  世界に委ねたこと: 遭遇の有無、負傷・生還、繁殖、捕食、季節の推移");
        output.WriteLine();
        output.WriteLine("  依頼板は世界を直接操作しません。条件を提示し、他者の判断を通じて働きかけます。");
    }

    private static string RequestName(
        GuildRequestState request,
        IReadOnlyDictionary<string, string> speciesNames) =>
        $"{speciesNames[request.TargetSpeciesId]}" +
        (request.Kind == GuildRequestKind.Survey ? "調査" : "1体討伐");

    private static string DecisionText(GuildRequestState request, AutonomyDecision decision) => decision.Cause switch
    {
        AutonomyDecisionCause.RewardTooLow =>
            $"保留（提示{request.Reward}銀に対し、最低{decision.RequiredReward}銀が必要）",
        AutonomyDecisionCause.DeadlineTooShort =>
            $"保留（往復と調査に最低{decision.ExpectedDurationDays}日必要）",
        AutonomyDecisionCause.GuildFundsUnavailable => "保留（ギルドの支払可能額が不足）",
        AutonomyDecisionCause.TargetUnsupported => "保留（現在の装備と技能では危険を評価できない）",
        AutonomyDecisionCause.SurveyIndicatesNoPopulation => "保留（最新調査では対象個体群を見込めない）",
        AutonomyDecisionCause.NoLandRoute => "保留（通行可能な陸路を見つけられない）",
        _ => "保留",
    };

    private static string PolicyName(ExpeditionPolicy policy) => policy switch
    {
        ExpeditionPolicy.SurvivalFirst => "生存優先",
        ExpeditionPolicy.ObjectiveFirst => "目的優先",
        _ => policy.ToString(),
    };

    private static string StatusName(GuildRequestStatus status) => status switch
    {
        GuildRequestStatus.Posted => "掲示中",
        GuildRequestStatus.Accepted => "遠征中",
        GuildRequestStatus.Completed => "達成",
        GuildRequestStatus.ReturnedWithoutCompletion => "未達成で帰還",
        GuildRequestStatus.NoReturn => "帰還なし",
        GuildRequestStatus.Expired => "期限切れ",
        GuildRequestStatus.Withdrawn => "取り下げ",
        _ => status.ToString(),
    };

    private static string FormatDate(long elapsedDays)
    {
        int dayOfYear = (int)(elapsedDays % CampaignClock.DaysPerYear);
        int year = checked(1 + (int)(elapsedDays / CampaignClock.DaysPerYear));
        var season = (Season)(dayOfYear / CampaignClock.DaysPerSeason);
        int dayOfSeason = dayOfYear % CampaignClock.DaysPerSeason;
        return $"{year}年 {WorldClock.SeasonName(season)} " +
               $"{dayOfSeason / CampaignClock.DaysPerWeek + 1}週 " +
               $"{dayOfSeason % CampaignClock.DaysPerWeek + 1}日";
    }

    private sealed class UserFinishedSetupException : Exception
    {
    }
}
