using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Expeditions;

namespace IsekaiSim.Game.Guild;

/// <summary>
/// 依頼板と自律する冒険者を、世界の真実を処理する <see cref="CampaignSession"/> の外側へ重ねる。
/// プレイヤー向けの変更APIは依頼板操作と時間進行だけに限定する。
/// </summary>
public sealed class GuildSession : IGuildRequestBoard
{
    public const int SurveyInformationLifetimeDays = CampaignClock.DaysPerSeason;

    private readonly CampaignSession _campaign;
    private readonly Dictionary<string, MonsterDefinition> _monsters;
    private readonly Dictionary<string, AutonomousPartyProfile> _partyProfiles;
    private readonly Dictionary<string, GuildRequestState> _requests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SurveyMissionState> _surveyMissions = new(StringComparer.Ordinal);
    private readonly List<GuildBelief> _beliefs = [];
    private readonly List<GuildReport> _reports = [];
    private readonly List<GuildPlayerEvent> _events = [];
    private int _nextRequestNumber = 1;
    private int _nextReportNumber = 1;
    private int _nextBeliefNumber = 1;
    private long _nextEventSequence = 1;

    public int Treasury { get; private set; }
    public int BoardCapacity { get; }
    public long ElapsedDays => _campaign.Simulation.Timeline.ElapsedDays;
    public CampaignDate CurrentDate => _campaign.Simulation.Timeline.CurrentDate;
    public int CompletedSeasonTicks => _campaign.Simulation.World.Clock.TotalTicks;

    public IReadOnlyList<GuildRequestState> Board => _requests.Values
        .OrderBy(request => request.RequestId, StringComparer.Ordinal)
        .Select(CloneRequest)
        .ToArray();

    public IReadOnlyList<GuildBelief> Beliefs => _beliefs.Select(CloneBelief).ToArray();
    public IReadOnlyList<GuildReport> Reports => _reports.Select(CloneReport).ToArray();
    public IReadOnlyList<GuildPlayerEvent> Events => _events.ToArray();
    public IReadOnlyList<AutonomousPartyProfile> PartyProfiles => _partyProfiles.Values
        .OrderBy(profile => profile.PartyId, StringComparer.Ordinal)
        .ToArray();

    public GuildSession(
        CampaignSession campaign,
        IEnumerable<MonsterDefinition> monsters,
        IEnumerable<AutonomousPartyProfile> partyProfiles,
        int treasury = 30,
        int boardCapacity = 2)
    {
        ArgumentNullException.ThrowIfNull(campaign);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(partyProfiles);
        if (treasury < 0)
            throw new ArgumentOutOfRangeException(nameof(treasury), treasury, "運営資金は0以上である必要があります。");
        if (boardCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(boardCapacity), boardCapacity, "依頼板には1枠以上必要です。");

        MonsterDefinition[] catalog = CampaignSession.SnapshotMonsterCatalog(monsters);
        if (!string.Equals(
                campaign.MonsterCatalogFingerprint,
                CampaignSession.ComputeMonsterCatalogFingerprint(catalog),
                StringComparison.Ordinal))
            throw new ArgumentException("遠征とギルドのモンスター台帳が一致しません。", nameof(monsters));

        AutonomousPartyProfile[] profiles = partyProfiles.ToArray();
        if (profiles.Length == 0)
            throw new ArgumentException("自律行動するパーティーが一組以上必要です。", nameof(partyProfiles));
        ValidateProfiles(campaign, profiles);

        _campaign = campaign;
        _monsters = catalog.ToDictionary(monster => monster.Id, StringComparer.Ordinal);
        _partyProfiles = profiles.ToDictionary(profile => profile.PartyId, StringComparer.Ordinal);
        Treasury = treasury;
        BoardCapacity = boardCapacity;
    }

    /// <summary>依頼を掲示する。ここでは受注者、経路、隊列、戦闘方針を指定できない。</summary>
    public string PostRequest(PostRequestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommand(command);
        if (OpenRequestCount() >= BoardCapacity)
            throw new InvalidOperationException($"依頼板の{BoardCapacity}枠が埋まっています。");

        string requestId = $"guild-request-{_nextRequestNumber:D8}";
        _nextRequestNumber = checked(_nextRequestNumber + 1);
        long deadlineDay = checked(ElapsedDays + command.DeadlineDays);
        var request = new GuildRequestState
        {
            RequestId = requestId,
            Kind = command.Kind,
            TargetRegionId = command.TargetRegionId,
            TargetSpeciesId = command.TargetSpeciesId,
            Reward = command.Reward,
            PostedDay = ElapsedDays,
            DeadlineDay = deadlineDay,
            Status = GuildRequestStatus.Posted,
        };
        _requests.Add(requestId, request);
        Record(GuildPlayerEventKind.RequestPosted, requestId);
        return requestId;
    }

    public void WithdrawRequest(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        if (!_requests.TryGetValue(requestId, out GuildRequestState? request))
            throw new ArgumentException($"依頼 '{requestId}' は存在しません。", nameof(requestId));
        if (request.Status != GuildRequestStatus.Posted)
            throw new InvalidOperationException("受注済み、終了済み、または期限切れの依頼は取り下げられません。");

        _requests[requestId] = request with
        {
            Status = GuildRequestStatus.Withdrawn,
            CompletedDay = ElapsedDays,
        };
        Record(GuildPlayerEventKind.RequestWithdrawn, requestId);
    }

    public GuildRequestState? FindRequest(string requestId) =>
        _requests.TryGetValue(requestId, out GuildRequestState? request)
            ? CloneRequest(request)
            : null;

    /// <summary>時間を進めず、現在の掲示と帰還済み報告だけで冒険者に依頼板を再評価させる。</summary>
    public void ReviewBoard()
    {
        ExpirePostedRequests();
        DispatchAvailableParties();
    }

    /// <summary>各日の朝に冒険者が掲示を評価し、その後で世界と遠征を1日進める。</summary>
    public void AdvanceDays(long days)
    {
        if (days < 0)
            throw new ArgumentOutOfRangeException(nameof(days), days, "進める日数は0以上である必要があります。");

        for (long index = 0; index < days; index++)
        {
            ReviewBoard();
            int seasonTicksBefore = CompletedSeasonTicks;
            _campaign.AdvanceDays(1);
            if (CompletedSeasonTicks != seasonTicksBefore)
                Record(GuildPlayerEventKind.SeasonChanged);
            ResolveSurveyMilestones();
            ReconcileCullExpeditions();
            ExpirePostedRequests();
        }
    }

    internal GuildSave CaptureSave() => new()
    {
        FormatVersion = GuildSave.CurrentFormatVersion,
        Campaign = CampaignSave.Capture(_campaign),
        Treasury = Treasury,
        BoardCapacity = BoardCapacity,
        NextRequestNumber = _nextRequestNumber,
        NextReportNumber = _nextReportNumber,
        NextBeliefNumber = _nextBeliefNumber,
        NextEventSequence = _nextEventSequence,
        PartyProfiles = PartyProfiles.ToArray(),
        Requests = Board.ToArray(),
        SurveyMissions = _surveyMissions.Values
            .OrderBy(mission => mission.RequestId, StringComparer.Ordinal)
            .Select(CloneSurveyMission)
            .ToArray(),
        Beliefs = Beliefs.ToArray(),
        Reports = Reports.ToArray(),
        Events = Events.ToArray(),
    };

    internal void RestoreGuildState(GuildSave save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (_requests.Count != 0 || _surveyMissions.Count != 0 ||
            _beliefs.Count != 0 || _reports.Count != 0 || _events.Count != 0)
            throw new InvalidOperationException("ギルド状態は空のセッションにだけ復元できます。");
        if (save.NextRequestNumber < 1 || save.NextReportNumber < 1 ||
            save.NextBeliefNumber < 1 || save.NextEventSequence < 1)
            throw new InvalidDataException("ギルドの連番状態が不正です。");
        if (save.Requests.Any(request => request is null) ||
            save.SurveyMissions.Any(mission => mission is null) ||
            save.Beliefs.Any(belief => belief is null) ||
            save.Reports.Any(report => report is null) ||
            save.Events.Any(entry => entry is null))
            throw new InvalidDataException("ギルドセーブにnullの状態要素があります。");

        Treasury = save.Treasury;
        _nextRequestNumber = save.NextRequestNumber;
        _nextReportNumber = save.NextReportNumber;
        _nextBeliefNumber = save.NextBeliefNumber;
        _nextEventSequence = save.NextEventSequence;
        foreach (GuildRequestState request in save.Requests.Select(CloneRequest))
            _requests.Add(request.RequestId, request);
        foreach (SurveyMissionState mission in save.SurveyMissions.Select(CloneSurveyMission))
            _surveyMissions.Add(mission.RequestId, mission);
        _beliefs.AddRange(save.Beliefs.Select(CloneBelief));
        _reports.AddRange(save.Reports.Select(CloneReport));
        _events.AddRange(save.Events);
        ValidateRestoredState();
    }

    private void DispatchAvailableParties()
    {
        while (true)
        {
            AutonomousPartyProfile[] available = _partyProfiles.Values
                .Where(IsPartyAvailable)
                .OrderBy(profile => profile.PartyId, StringComparer.Ordinal)
                .ToArray();
            GuildRequestState[] posted = _requests.Values
                .Where(request => request.Status == GuildRequestStatus.Posted)
                .OrderBy(request => request.RequestId, StringComparer.Ordinal)
                .ToArray();
            if (available.Length == 0 || posted.Length == 0)
                return;

            var evaluations = new List<(GuildRequestState Request, AutonomousPartyProfile Profile, AutonomyDecision Decision)>();
            foreach (GuildRequestState request in posted)
            foreach (AutonomousPartyProfile profile in available)
                evaluations.Add((request, profile, Evaluate(request, profile)));

            foreach (GuildRequestState request in posted)
            {
                AutonomyDecision best = evaluations
                    .Where(item => item.Request.RequestId == request.RequestId)
                    .Select(item => item.Decision)
                    .OrderBy(decision => decision.Cause == AutonomyDecisionCause.Accepted ? 0 : 1)
                    .ThenBy(decision => decision.RequiredReward)
                    .ThenBy(decision => decision.PartyId, StringComparer.Ordinal)
                    .First();
                UpdateDecision(request, best);
            }

            (GuildRequestState Request, AutonomousPartyProfile Profile, AutonomyDecision Decision)? selected = evaluations
                .Where(item => item.Decision.Cause == AutonomyDecisionCause.Accepted)
                .OrderBy(item => item.Request.DeadlineDay)
                .ThenByDescending(item => item.Request.Reward - item.Decision.RequiredReward)
                .ThenBy(item => item.Request.RequestId, StringComparer.Ordinal)
                .ThenBy(item => item.Profile.PartyId, StringComparer.Ordinal)
                .Cast<(GuildRequestState, AutonomousPartyProfile, AutonomyDecision)?>()
                .FirstOrDefault();
            if (selected is null)
                return;

            AcceptRequest(selected.Value.Request.RequestId, selected.Value.Profile, selected.Value.Decision);
        }
    }

    private AutonomyDecision Evaluate(GuildRequestState request, AutonomousPartyProfile profile)
    {
        PartyState party = _campaign.FindParty(profile.PartyId)
            ?? throw new InvalidDataException($"パーティー '{profile.PartyId}' が遠征状態に存在しません。");
        string[] route = FindLandRoute(party.CurrentRegionId, request.TargetRegionId) ?? [];
        if (route.Length < 2)
            return Decision(profile, AutonomyDecisionCause.NoLandRoute, 0, 0, false, 0, route);

        int duration = checked(2 * (route.Length - 1) + 1);
        GuildBelief? surveyInformation = FindCurrentSurveyInformation(
            request.TargetRegionId,
            request.TargetSpeciesId);
        bool informed = surveyInformation is not null;
        int threat = 0;
        if (request.Kind == GuildRequestKind.Cull)
        {
            MonsterDefinition[] supported = _monsters.Values
                .Where(monster => monster.SpeciesId == request.TargetSpeciesId)
                .Where(CombatProfileFactory.CanCreate)
                .ToArray();
            if (supported.Length == 0)
                return Decision(profile, AutonomyDecisionCause.TargetUnsupported, 0, duration, informed, 0, route);
            threat = supported.Max(monster => Math.Max(1, monster.Threat));
            if (surveyInformation?.EstimatedPopulationUpper == 0.0)
            {
                return Decision(
                    profile,
                    AutonomyDecisionCause.SurveyIndicatesNoPopulation,
                    0,
                    duration,
                    informed,
                    threat,
                    route);
            }
        }

        int requiredReward = checked(
            profile.PreparationCost + profile.DailyCost * duration +
            (request.Kind == GuildRequestKind.Cull ? profile.ThreatCost * threat : 0) +
            (request.Kind == GuildRequestKind.Cull && !informed ? profile.UnknownRiskCost : 0) -
            (request.Kind == GuildRequestKind.Survey ? profile.SurveyPreferenceDiscount : 0));
        requiredReward = Math.Max(1, requiredReward);

        AutonomyDecisionCause cause = checked(ElapsedDays + duration) > request.DeadlineDay
            ? AutonomyDecisionCause.DeadlineTooShort
            : Treasury < request.Reward
                ? AutonomyDecisionCause.GuildFundsUnavailable
                : request.Reward < requiredReward
                    ? AutonomyDecisionCause.RewardTooLow
                    : AutonomyDecisionCause.Accepted;
        return Decision(profile, cause, requiredReward, duration, informed, threat, route);
    }

    private void AcceptRequest(
        string requestId,
        AutonomousPartyProfile profile,
        AutonomyDecision decision)
    {
        GuildRequestState request = _requests[requestId];
        if (request.Status != GuildRequestStatus.Posted || decision.Cause != AutonomyDecisionCause.Accepted)
            throw new InvalidOperationException("受注できない依頼が選択されました。");
        if (Treasury < request.Reward)
            throw new InvalidOperationException("受注報酬を支払う運営資金がありません。");

        Treasury -= request.Reward;
        string? expeditionId = null;
        if (request.Kind == GuildRequestKind.Survey)
        {
            int routeLegs = decision.Route.Length - 1;
            _surveyMissions.Add(requestId, new SurveyMissionState
            {
                RequestId = requestId,
                PartyId = profile.PartyId,
                Route = decision.Route.ToArray(),
                ObservationDay = checked(ElapsedDays + routeLegs + 1),
                ReturnDay = checked(ElapsedDays + decision.ExpectedDurationDays),
            });
        }
        else
        {
            PartyState party = _campaign.FindParty(profile.PartyId)
                ?? throw new InvalidDataException($"パーティー '{profile.PartyId}' が見つかりません。");
            expeditionId = _campaign.StartExpedition(new ExpeditionOrder
            {
                RequestId = request.RequestId,
                PartyId = profile.PartyId,
                OriginRegionId = party.CurrentRegionId,
                TargetRegionId = request.TargetRegionId,
                TargetSpeciesId = request.TargetSpeciesId,
                Route = decision.Route.ToArray(),
                Policy = profile.CombatPolicy,
            });
        }

        _requests[requestId] = request with
        {
            Status = GuildRequestStatus.Accepted,
            AcceptedPartyId = profile.PartyId,
            ExpeditionId = expeditionId,
            AcceptedDay = ElapsedDays,
            LastDecision = CloneDecision(decision),
        };
        Record(GuildPlayerEventKind.RequestAccepted, requestId, profile.PartyId, decision.Cause);
    }

    private void ResolveSurveyMilestones()
    {
        foreach (string requestId in _surveyMissions.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            SurveyMissionState mission = _surveyMissions[requestId];
            GuildRequestState request = _requests[requestId];
            if (!mission.ObservationCaptured && ElapsedDays >= mission.ObservationDay)
            {
                double population = _campaign.Simulation.World.Map[request.TargetRegionId]
                    .CountOf(request.TargetSpeciesId);
                mission = mission with
                {
                    ObservationCaptured = true,
                    ObservedPopulation = population,
                };
                _surveyMissions[requestId] = mission;
            }

            if (ElapsedDays < mission.ReturnDay)
                continue;
            if (!mission.ObservationCaptured || mission.ObservedPopulation is null)
                throw new InvalidDataException($"調査 '{requestId}' は観測せずに帰還しようとしています。");

            (double lower, double upper) = EstimatePopulationRange(mission.ObservedPopulation.Value);
            GuildReport report = CreateReport(
                request,
                GuildReportOutcome.SurveyCompleted,
                mission.ObservationDay,
                lower,
                upper,
                defeatedCount: null,
                battleRounds: null,
                casualties: null);
            AddReportAndBelief(report, GuildBeliefKind.PopulationEstimate, lower, upper, minimumObserved: null);
            _requests[requestId] = request with
            {
                Status = GuildRequestStatus.Completed,
                CompletedDay = ElapsedDays,
            };
            _surveyMissions.Remove(requestId);
        }
    }

    private void ReconcileCullExpeditions()
    {
        foreach (GuildRequestState request in _requests.Values
                     .Where(item => item.Kind == GuildRequestKind.Cull &&
                                    item.Status == GuildRequestStatus.Accepted)
                     .OrderBy(item => item.RequestId, StringComparer.Ordinal)
                     .ToArray())
        {
            ExpeditionRuntimeState expedition = _campaign.FindExpedition(request.ExpeditionId!)
                ?? throw new InvalidDataException($"依頼 '{request.RequestId}' の遠征が見つかりません。");
            if (expedition.Stage == ExpeditionStage.Lost)
            {
                long expectedReturnDay = checked(
                    request.AcceptedDay!.Value + request.LastDecision!.ExpectedDurationDays);
                if (ElapsedDays < expectedReturnDay)
                    continue;
                _requests[request.RequestId] = request with
                {
                    Status = GuildRequestStatus.NoReturn,
                    CompletedDay = ElapsedDays,
                };
                Record(GuildPlayerEventKind.PartyDidNotReturn, request.RequestId, request.AcceptedPartyId);
                continue;
            }
            if (expedition.Stage != ExpeditionStage.Completed)
                continue;

            ExpeditionReport returned = _campaign.FindReport(expedition.ExpeditionId)
                ?? throw new InvalidDataException($"帰還した遠征 '{expedition.ExpeditionId}' に報告がありません。");
            bool completed = returned.Outcome == ExpeditionBattleOutcome.Victory;
            GuildReport report = CreateReport(
                request,
                completed ? GuildReportOutcome.ObjectiveCompleted : GuildReportOutcome.ReturnedWithoutCompletion,
                expedition.ResolvedDay
                    ?? throw new InvalidDataException($"遠征 '{expedition.ExpeditionId}' に解決日がありません。"),
                estimatedLower: null,
                estimatedUpper: null,
                returned.DefeatedCount,
                returned.Rounds,
                returned.Casualties);
            GuildBeliefKind beliefKind = returned.MonsterId is null
                ? GuildBeliefKind.NotObserved
                : GuildBeliefKind.PresenceConfirmed;
            AddReportAndBelief(
                report,
                beliefKind,
                estimatedLower: null,
                estimatedUpper: null,
                minimumObserved: returned.MonsterId is null ? null : 1.0);
            _requests[request.RequestId] = request with
            {
                Status = completed
                    ? GuildRequestStatus.Completed
                    : GuildRequestStatus.ReturnedWithoutCompletion,
                CompletedDay = ElapsedDays,
            };
        }
    }

    private GuildReport CreateReport(
        GuildRequestState request,
        GuildReportOutcome outcome,
        long observedDay,
        double? estimatedLower,
        double? estimatedUpper,
        double? defeatedCount,
        int? battleRounds,
        int? casualties)
    {
        PartyState party = _campaign.FindParty(request.AcceptedPartyId!)
            ?? throw new InvalidDataException($"報告者 '{request.AcceptedPartyId}' が見つかりません。");
        string reportId = $"guild-report-{_nextReportNumber:D8}";
        _nextReportNumber = checked(_nextReportNumber + 1);
        return new GuildReport
        {
            ReportId = reportId,
            RequestId = request.RequestId,
            Outcome = outcome,
            PartyId = party.PartyId,
            TargetRegionId = request.TargetRegionId,
            TargetSpeciesId = request.TargetSpeciesId,
            ObservedDay = observedDay,
            ReceivedDay = ElapsedDays,
            EstimatedPopulationLower = estimatedLower,
            EstimatedPopulationUpper = estimatedUpper,
            DefeatedCount = defeatedCount,
            BattleRounds = battleRounds,
            Casualties = casualties,
            Members = party.Members.OfType<CombatantState>()
                .Select(member => new GuildMemberCondition(
                    member.CombatantId,
                    member.Profile.Id,
                    member.CurrentHp,
                    member.MaxHp))
                .ToArray(),
        };
    }

    private void AddReportAndBelief(
        GuildReport report,
        GuildBeliefKind beliefKind,
        double? estimatedLower,
        double? estimatedUpper,
        double? minimumObserved)
    {
        _reports.Add(CloneReport(report));
        string beliefId = $"guild-belief-{_nextBeliefNumber:D8}";
        _nextBeliefNumber = checked(_nextBeliefNumber + 1);
        _beliefs.Add(new GuildBelief
        {
            BeliefId = beliefId,
            SourceReportId = report.ReportId,
            Kind = beliefKind,
            RegionId = report.TargetRegionId,
            SpeciesId = report.TargetSpeciesId,
            ObservedDay = report.ObservedDay,
            ReceivedDay = report.ReceivedDay,
            Confidence = beliefKind switch
            {
                GuildBeliefKind.PopulationEstimate => "中",
                GuildBeliefKind.PresenceConfirmed => "高",
                GuildBeliefKind.NotObserved => "低",
                _ => throw new ArgumentOutOfRangeException(nameof(beliefKind)),
            },
            EstimatedPopulationLower = estimatedLower,
            EstimatedPopulationUpper = estimatedUpper,
            MinimumObserved = minimumObserved,
        });
        Record(GuildPlayerEventKind.ReportReceived, report.RequestId, report.PartyId, reportId: report.ReportId);
    }

    private void ExpirePostedRequests()
    {
        foreach (GuildRequestState request in _requests.Values
                     .Where(item => item.Status == GuildRequestStatus.Posted &&
                                    ElapsedDays >= item.DeadlineDay)
                     .OrderBy(item => item.RequestId, StringComparer.Ordinal)
                     .ToArray())
        {
            _requests[request.RequestId] = request with
            {
                Status = GuildRequestStatus.Expired,
                CompletedDay = ElapsedDays,
            };
            Record(GuildPlayerEventKind.RequestExpired, request.RequestId);
        }
    }

    private bool IsPartyAvailable(AutonomousPartyProfile profile)
    {
        PartyState? party = _campaign.FindParty(profile.PartyId);
        return party is not null && party.ActiveExpeditionId is null &&
               party.Members.Any(member => member is { IsAlive: true }) &&
               !_requests.Values.Any(request => request.Status == GuildRequestStatus.Accepted &&
                                                request.AcceptedPartyId == profile.PartyId);
    }

    private GuildBelief? FindCurrentSurveyInformation(string regionId, string speciesId) =>
        _beliefs
            .Where(belief =>
                belief.Kind == GuildBeliefKind.PopulationEstimate &&
                belief.RegionId == regionId && belief.SpeciesId == speciesId &&
                ElapsedDays - belief.ObservedDay <= SurveyInformationLifetimeDays)
            .OrderByDescending(belief => belief.ObservedDay)
            .ThenByDescending(belief => belief.ReceivedDay)
            .FirstOrDefault();

    private void UpdateDecision(GuildRequestState request, AutonomyDecision decision)
    {
        if (DecisionsEquivalent(request.LastDecision, decision))
            return;
        _requests[request.RequestId] = request with { LastDecision = CloneDecision(decision) };
        Record(
            GuildPlayerEventKind.EvaluationChanged,
            request.RequestId,
            decision.PartyId,
            decision.Cause);
    }

    private string[]? FindLandRoute(string originRegionId, string targetRegionId)
    {
        if (originRegionId == targetRegionId)
            return [originRegionId];
        var frontier = new Queue<string>();
        var predecessor = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [originRegionId] = null,
        };
        frontier.Enqueue(originRegionId);
        while (frontier.Count > 0)
        {
            string currentId = frontier.Dequeue();
            Region current = _campaign.Simulation.World.Map[currentId];
            foreach (string next in current.Links
                         .Where(link => link.Passage == PassageKind.Land)
                         .Select(link => link.To)
                         .Order(StringComparer.Ordinal))
            {
                if (!predecessor.TryAdd(next, currentId))
                    continue;
                if (next == targetRegionId)
                {
                    var path = new List<string> { next };
                    string? step = currentId;
                    while (step is not null)
                    {
                        path.Add(step);
                        step = predecessor[step];
                    }
                    path.Reverse();
                    return path.ToArray();
                }
                frontier.Enqueue(next);
            }
        }
        return null;
    }

    private static (double Lower, double Upper) EstimatePopulationRange(double population)
    {
        if (!double.IsFinite(population) || population < 0.0)
            throw new InvalidDataException("調査対象の個体数が不正です。");
        if (population == 0.0)
            return (0.0, 0.0);
        double magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(population)));
        double lower = Math.Floor(population * 0.9 / magnitude) * magnitude;
        double upper = Math.Ceiling(population * 1.1 / magnitude) * magnitude;
        return (Math.Max(0.0, lower), Math.Max(magnitude, upper));
    }

    private void ValidateCommand(PostRequestCommand command)
    {
        if (!Enum.IsDefined(command.Kind))
            throw new ArgumentOutOfRangeException(nameof(command), "依頼種別が未対応です。");
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TargetRegionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TargetSpeciesId);
        if (_campaign.Simulation.World.Map.Find(command.TargetRegionId) is null)
            throw new ArgumentException($"地域 '{command.TargetRegionId}' は存在しません。", nameof(command));
        if (_campaign.Simulation.World.FindSpecies(command.TargetSpeciesId) is null)
            throw new ArgumentException($"種 '{command.TargetSpeciesId}' は存在しません。", nameof(command));
        if (command.Reward < 1)
            throw new ArgumentOutOfRangeException(nameof(command), "報酬は1以上である必要があります。");
        if (command.DeadlineDays < 1)
            throw new ArgumentOutOfRangeException(nameof(command), "期限は1日以上である必要があります。");
        _ = checked(ElapsedDays + command.DeadlineDays);
    }

    private int OpenRequestCount() => _requests.Values.Count(request => request.Status is
        GuildRequestStatus.Posted or GuildRequestStatus.Accepted);

    private void Record(
        GuildPlayerEventKind kind,
        string? requestId = null,
        string? partyId = null,
        AutonomyDecisionCause? cause = null,
        string? reportId = null)
    {
        _events.Add(new GuildPlayerEvent
        {
            Sequence = _nextEventSequence,
            Day = ElapsedDays,
            Kind = kind,
            RequestId = requestId,
            PartyId = partyId,
            DecisionCause = cause,
            ReportId = reportId,
        });
        _nextEventSequence = checked(_nextEventSequence + 1);
    }

    private void ValidateRestoredState()
    {
        if (Treasury < 0 || BoardCapacity < 1 || OpenRequestCount() > BoardCapacity)
            throw new InvalidDataException("ギルド資金または依頼板容量が不正です。");
        if (_requests.Keys.Any(string.IsNullOrWhiteSpace) ||
            _beliefs.Select(item => item.BeliefId).Distinct(StringComparer.Ordinal).Count() != _beliefs.Count ||
            _reports.Select(item => item.ReportId).Distinct(StringComparer.Ordinal).Count() != _reports.Count ||
            _events.Select(item => item.Sequence).Distinct().Count() != _events.Count ||
            !_events.Select(item => item.Sequence).SequenceEqual(_events.Select(item => item.Sequence).Order()) ||
            !_events.Select(item => item.Day).SequenceEqual(_events.Select(item => item.Day).Order()))
            throw new InvalidDataException("ギルドのIDまたはイベント列が不正です。");
        if (_events.Any(item => item.Day < 0 || item.Day > ElapsedDays) ||
            (_events.Count > 0 && _nextEventSequence <= _events.Max(item => item.Sequence)))
            throw new InvalidDataException("ギルドイベントの日時または次連番が不正です。");

        ValidateNextNumber(_requests.Keys, "guild-request-", _nextRequestNumber, "依頼");
        ValidateNextNumber(_reports.Select(item => item.ReportId), "guild-report-", _nextReportNumber, "報告");
        ValidateNextNumber(_beliefs.Select(item => item.BeliefId), "guild-belief-", _nextBeliefNumber, "信念");

        foreach (SurveyMissionState mission in _surveyMissions.Values)
            ValidateRestoredSurveyMission(mission);

        foreach (GuildReport report in _reports)
        {
            ValidateRestoredReport(report);
            if (_beliefs.Count(belief => belief.SourceReportId == report.ReportId) != 1)
                throw new InvalidDataException($"報告 '{report.ReportId}' と信念が1対1ではありません。");
        }

        foreach (GuildBelief belief in _beliefs)
        {
            GuildReport? source = _reports.SingleOrDefault(report => report.ReportId == belief.SourceReportId);
            if (source is null || source.TargetRegionId != belief.RegionId ||
                source.TargetSpeciesId != belief.SpeciesId || source.ObservedDay != belief.ObservedDay ||
                source.ReceivedDay != belief.ReceivedDay || string.IsNullOrWhiteSpace(belief.Confidence) ||
                !Enum.IsDefined(belief.Kind) || !BeliefMetricsAreValid(belief, source))
                throw new InvalidDataException($"信念 '{belief.BeliefId}' の情報源が不正です。");
        }

        foreach (GuildRequestState request in _requests.Values)
            ValidateRestoredRequest(request);

        foreach (GuildPlayerEvent entry in _events)
        {
            if (!Enum.IsDefined(entry.Kind) ||
                entry.DecisionCause is { } cause && !Enum.IsDefined(cause) ||
                entry.RequestId is not null && !_requests.ContainsKey(entry.RequestId) ||
                entry.ReportId is not null && _reports.All(report => report.ReportId != entry.ReportId) ||
                entry.PartyId is not null && !_partyProfiles.ContainsKey(entry.PartyId))
                throw new InvalidDataException($"ギルドイベント '{entry.Sequence}' の参照が不正です。");
        }
    }

    private void ValidateRestoredRequest(GuildRequestState request)
    {
        if (string.IsNullOrWhiteSpace(request.RequestId) ||
            string.IsNullOrWhiteSpace(request.TargetRegionId) ||
            string.IsNullOrWhiteSpace(request.TargetSpeciesId) || request.Reward < 1 ||
            _campaign.Simulation.World.Map.Find(request.TargetRegionId) is null ||
            _campaign.Simulation.World.FindSpecies(request.TargetSpeciesId) is null ||
            request.PostedDay < 0 || request.PostedDay > ElapsedDays ||
            request.DeadlineDay <= request.PostedDay || request.CompletedDay > ElapsedDays ||
            request.AcceptedDay > ElapsedDays || !Enum.IsDefined(request.Kind) || !Enum.IsDefined(request.Status))
            throw new InvalidDataException($"依頼 '{request.RequestId}' の日時または状態が不正です。");

        bool acceptedAtSomePoint = request.Status is GuildRequestStatus.Accepted or
            GuildRequestStatus.Completed or GuildRequestStatus.ReturnedWithoutCompletion or
            GuildRequestStatus.NoReturn;
        bool terminal = request.Status is not GuildRequestStatus.Posted and not GuildRequestStatus.Accepted;
        if (acceptedAtSomePoint != (request.AcceptedPartyId is not null && request.AcceptedDay is not null) ||
            terminal != (request.CompletedDay is not null) ||
            request.AcceptedDay is { } acceptedDay && acceptedDay < request.PostedDay ||
            request.CompletedDay is { } completedDay &&
            request.AcceptedDay is { } accepted && completedDay < accepted)
            throw new InvalidDataException($"依頼 '{request.RequestId}' の受注・完了日時が状態と一致しません。");
        if (acceptedAtSomePoint &&
            (!_partyProfiles.ContainsKey(request.AcceptedPartyId!) ||
             request.LastDecision is not { Cause: AutonomyDecisionCause.Accepted } ||
             request.LastDecision.PartyId != request.AcceptedPartyId))
            throw new InvalidDataException($"依頼 '{request.RequestId}' の自律受注判断がありません。");
        if (request.LastDecision is not null)
            ValidateDecision(request, request.LastDecision);

        GuildReport[] reports = _reports.Where(report => report.RequestId == request.RequestId).ToArray();
        if (request.Kind == GuildRequestKind.Survey)
        {
            bool hasMission = _surveyMissions.ContainsKey(request.RequestId);
            if (request.Status == GuildRequestStatus.Accepted && !hasMission ||
                request.Status != GuildRequestStatus.Accepted && hasMission ||
                request.ExpeditionId is not null)
                throw new InvalidDataException($"調査依頼 '{request.RequestId}' の進行状態が不正です。");
        }
        else if (request.ExpeditionId is not null)
        {
            ExpeditionRuntimeState expedition = _campaign.FindExpedition(request.ExpeditionId)
                ?? throw new InvalidDataException($"依頼 '{request.RequestId}' の遠征が存在しません。");
            if (expedition.Order.RequestId != request.RequestId ||
                expedition.Order.PartyId != request.AcceptedPartyId ||
                expedition.Order.TargetRegionId != request.TargetRegionId ||
                expedition.Order.TargetSpeciesId != request.TargetSpeciesId ||
                request.Status == GuildRequestStatus.NoReturn && expedition.Stage != ExpeditionStage.Lost ||
                request.Status is GuildRequestStatus.Completed or GuildRequestStatus.ReturnedWithoutCompletion &&
                expedition.Stage != ExpeditionStage.Completed)
                throw new InvalidDataException($"依頼 '{request.RequestId}' と遠征が一致しません。");
        }
        else if (request.Status is GuildRequestStatus.Accepted or GuildRequestStatus.Completed or
                 GuildRequestStatus.ReturnedWithoutCompletion or GuildRequestStatus.NoReturn)
        {
            throw new InvalidDataException($"討伐依頼 '{request.RequestId}' に遠征がありません。");
        }

        bool shouldHaveReport = request.Status is
            GuildRequestStatus.Completed or GuildRequestStatus.ReturnedWithoutCompletion;
        if (reports.Length != (shouldHaveReport ? 1 : 0))
            throw new InvalidDataException($"依頼 '{request.RequestId}' の報告数が状態と一致しません。");
    }

    private void ValidateRestoredSurveyMission(SurveyMissionState mission)
    {
        if (!_requests.TryGetValue(mission.RequestId, out GuildRequestState? request) ||
            request.Kind != GuildRequestKind.Survey || request.Status != GuildRequestStatus.Accepted ||
            request.AcceptedPartyId != mission.PartyId || mission.Route is null || mission.Route.Length < 2 ||
            request.AcceptedDay is null || request.LastDecision is null ||
            !mission.Route.SequenceEqual(request.LastDecision.Route, StringComparer.Ordinal))
            throw new InvalidDataException($"調査 '{mission.RequestId}' の依頼・経路対応が不正です。");

        int routeLegs = mission.Route.Length - 1;
        long expectedObservation = checked(request.AcceptedDay.Value + routeLegs + 1);
        long expectedReturn = checked(request.AcceptedDay.Value + 2L * routeLegs + 1);
        if (mission.ObservationDay != expectedObservation || mission.ReturnDay != expectedReturn ||
            mission.ReturnDay <= ElapsedDays ||
            mission.ObservationCaptured != (mission.ObservedPopulation is not null) ||
            mission.ObservationCaptured != (ElapsedDays >= mission.ObservationDay) ||
            mission.ObservedPopulation is { } population && (!double.IsFinite(population) || population < 0.0))
            throw new InvalidDataException($"調査 '{mission.RequestId}' の観測状態が不正です。");

        ValidateLandRoute(mission.Route, request.TargetRegionId);
    }

    private void ValidateRestoredReport(GuildReport report)
    {
        if (string.IsNullOrWhiteSpace(report.ReportId) ||
            !_requests.TryGetValue(report.RequestId, out GuildRequestState? request) ||
            report.PartyId != request.AcceptedPartyId || report.TargetRegionId != request.TargetRegionId ||
            report.TargetSpeciesId != request.TargetSpeciesId || report.ObservedDay < request.AcceptedDay ||
            report.ReceivedDay != request.CompletedDay || report.ObservedDay > report.ReceivedDay ||
            report.ReceivedDay > ElapsedDays || report.Members is null ||
            report.Members.Any(member => member is null || string.IsNullOrWhiteSpace(member.CombatantId) ||
                string.IsNullOrWhiteSpace(member.ProfileId) || member.MaximumHp < 1 ||
                member.CurrentHp < 0 || member.CurrentHp > member.MaximumHp))
            throw new InvalidDataException($"報告 '{report.ReportId}' の対象・日時・隊員状態が不正です。");

        if (request.Kind == GuildRequestKind.Survey)
        {
            if (report.Outcome != GuildReportOutcome.SurveyCompleted ||
                !ValidRange(report.EstimatedPopulationLower, report.EstimatedPopulationUpper) ||
                report.DefeatedCount is not null || report.BattleRounds is not null || report.Casualties is not null)
                throw new InvalidDataException($"調査報告 '{report.ReportId}' の数量が不正です。");
            return;
        }

        ExpeditionReport campaignReport = _campaign.FindReport(request.ExpeditionId!)
            ?? throw new InvalidDataException($"報告 '{report.ReportId}' に対応する遠征報告がありません。");
        GuildReportOutcome expectedOutcome = campaignReport.Outcome == ExpeditionBattleOutcome.Victory
            ? GuildReportOutcome.ObjectiveCompleted
            : GuildReportOutcome.ReturnedWithoutCompletion;
        if (report.Outcome != expectedOutcome || report.EstimatedPopulationLower is not null ||
            report.EstimatedPopulationUpper is not null || report.DefeatedCount != campaignReport.DefeatedCount ||
            report.BattleRounds != campaignReport.Rounds || report.Casualties != campaignReport.Casualties ||
            report.ObservedDay != _campaign.FindExpedition(request.ExpeditionId!)?.ResolvedDay ||
            report.ReceivedDay != campaignReport.ReturnedDay)
            throw new InvalidDataException($"討伐報告 '{report.ReportId}' が遠征報告と一致しません。");
    }

    private void ValidateDecision(GuildRequestState request, AutonomyDecision decision)
    {
        if (!_partyProfiles.TryGetValue(decision.PartyId, out AutonomousPartyProfile? profile) ||
            decision.RequiredReward < 0 || decision.ExpectedDurationDays < 0 ||
            decision.EstimatedThreat < 0 || decision.Route is null || !Enum.IsDefined(decision.Cause) ||
            !Enum.IsDefined(decision.CombatPolicy) || decision.CombatPolicy != profile.CombatPolicy)
            throw new InvalidDataException($"依頼 '{request.RequestId}' の自律判断が不正です。");
        if (decision.Route.Length > 0)
            ValidateLandRoute(decision.Route, request.TargetRegionId);
    }

    private void ValidateLandRoute(string[] route, string targetRegionId)
    {
        if (route.Length < 2 || route[^1] != targetRegionId)
            throw new InvalidDataException("ギルド遠征の陸路が不正です。");
        for (int index = 0; index < route.Length - 1; index++)
        {
            Region current = _campaign.Simulation.World.Map.Find(route[index])
                ?? throw new InvalidDataException("ギルド遠征の経路地域が存在しません。");
            if (!current.Links.Any(link => link.Passage == PassageKind.Land && link.To == route[index + 1]))
                throw new InvalidDataException("ギルド遠征に通行不能な経路があります。");
        }
    }

    private static bool BeliefMetricsAreValid(GuildBelief belief, GuildReport source) => belief.Kind switch
    {
        GuildBeliefKind.PopulationEstimate =>
            source.Outcome == GuildReportOutcome.SurveyCompleted &&
            ValidRange(belief.EstimatedPopulationLower, belief.EstimatedPopulationUpper) &&
            belief.EstimatedPopulationLower == source.EstimatedPopulationLower &&
            belief.EstimatedPopulationUpper == source.EstimatedPopulationUpper &&
            belief.MinimumObserved is null,
        GuildBeliefKind.PresenceConfirmed =>
            source.Outcome != GuildReportOutcome.SurveyCompleted &&
            belief.EstimatedPopulationLower is null && belief.EstimatedPopulationUpper is null &&
            belief.MinimumObserved is > 0.0,
        GuildBeliefKind.NotObserved =>
            source.Outcome == GuildReportOutcome.ReturnedWithoutCompletion &&
            belief.EstimatedPopulationLower is null && belief.EstimatedPopulationUpper is null &&
            belief.MinimumObserved is null,
        _ => false,
    };

    private static bool ValidRange(double? lower, double? upper) =>
        lower is { } low && upper is { } high && double.IsFinite(low) && double.IsFinite(high) &&
        low >= 0.0 && high >= low;

    private static void ValidateNextNumber(
        IEnumerable<string> ids,
        string prefix,
        int nextNumber,
        string label)
    {
        int maximum = 0;
        foreach (string id in ids)
        {
            if (!id.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(id[prefix.Length..], out int number) || number < 1)
                throw new InvalidDataException($"{label}ID '{id}' が不正です。");
            maximum = Math.Max(maximum, number);
        }
        if (nextNumber <= maximum)
            throw new InvalidDataException($"次の{label}連番が既存IDより先にありません。");
    }

    private static void ValidateProfiles(CampaignSession campaign, AutonomousPartyProfile[] profiles)
    {
        if (profiles.Any(profile => profile is null || string.IsNullOrWhiteSpace(profile.PartyId) ||
                                    string.IsNullOrWhiteSpace(profile.Name)) ||
            profiles.Select(profile => profile.PartyId).Distinct(StringComparer.Ordinal).Count() != profiles.Length)
            throw new ArgumentException("自律パーティーのIDと名前は空でなく、IDは一意である必要があります。", nameof(profiles));
        foreach (AutonomousPartyProfile profile in profiles)
        {
            if (campaign.FindParty(profile.PartyId) is null)
                throw new ArgumentException($"パーティー '{profile.PartyId}' は遠征状態に登録されていません。", nameof(profiles));
            if (!Enum.IsDefined(profile.CombatPolicy) || profile.PreparationCost < 0 || profile.DailyCost < 0 ||
                profile.ThreatCost < 0 || profile.UnknownRiskCost < 0 || profile.SurveyPreferenceDiscount < 0)
                throw new ArgumentException($"パーティー '{profile.PartyId}' の判断規則が不正です。", nameof(profiles));
        }
    }

    private static AutonomyDecision Decision(
        AutonomousPartyProfile profile,
        AutonomyDecisionCause cause,
        int requiredReward,
        int duration,
        bool informed,
        int threat,
        string[] route) => new()
        {
            PartyId = profile.PartyId,
            Cause = cause,
            RequiredReward = requiredReward,
            ExpectedDurationDays = duration,
            HadSurveyInformation = informed,
            EstimatedThreat = threat,
            Route = route.ToArray(),
            CombatPolicy = profile.CombatPolicy,
        };

    private static bool DecisionsEquivalent(AutonomyDecision? left, AutonomyDecision right) =>
        left is not null && left.PartyId == right.PartyId && left.Cause == right.Cause &&
        left.RequiredReward == right.RequiredReward &&
        left.ExpectedDurationDays == right.ExpectedDurationDays &&
        left.HadSurveyInformation == right.HadSurveyInformation &&
        left.EstimatedThreat == right.EstimatedThreat && left.CombatPolicy == right.CombatPolicy &&
        left.Route.SequenceEqual(right.Route, StringComparer.Ordinal);

    private static GuildRequestState CloneRequest(GuildRequestState request) => request with
    {
        LastDecision = request.LastDecision is null ? null : CloneDecision(request.LastDecision),
    };

    private static AutonomyDecision CloneDecision(AutonomyDecision decision) => decision with
    {
        Route = decision.Route.ToArray(),
    };

    private static GuildReport CloneReport(GuildReport report) => report with
    {
        Members = report.Members.ToArray(),
    };

    private static GuildBelief CloneBelief(GuildBelief belief) => belief with { };

    private static SurveyMissionState CloneSurveyMission(SurveyMissionState mission) => mission with
    {
        Route = mission.Route.ToArray(),
    };
}
