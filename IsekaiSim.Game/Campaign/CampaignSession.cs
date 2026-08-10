using System.Security.Cryptography;
using System.Text.Json;
using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Expeditions;

namespace IsekaiSim.Game.Campaign;

/// <summary>
/// 世界シミュレーションの上で、日単位の遠征を進めるアプリケーション層。
/// Core はギルドや冒険者を知らず、この層だけが両者を接続する。
/// </summary>
public sealed class CampaignSession
{
    private const double MinimumEncounterPopulation = 1.0;

    private readonly Dictionary<string, MonsterDefinition> _monsters;
    private readonly Dictionary<string, PartyState> _parties = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExpeditionRuntimeState> _expeditions = new(StringComparer.Ordinal);
    private readonly List<ExpeditionTruthEvent> _events = [];
    private readonly List<ExpeditionReport> _reports = [];
    private int _nextExpeditionNumber = 1;
    private long _nextEventSequence = 1;

    public Simulation Simulation { get; }
    public string MonsterCatalogFingerprint { get; }

    public IReadOnlyList<PartyState> Parties => _parties.Values
        .OrderBy(party => party.PartyId, StringComparer.Ordinal)
        .Select(CloneParty)
        .ToArray();

    public IReadOnlyList<ExpeditionRuntimeState> Expeditions => _expeditions.Values
        .OrderBy(expedition => expedition.ExpeditionId, StringComparer.Ordinal)
        .Select(CloneExpedition)
        .ToArray();

    public IReadOnlyList<ExpeditionTruthEvent> Events => _events.ToArray();
    public IReadOnlyList<ExpeditionReport> Reports => _reports.Select(CloneReport).ToArray();

    public CampaignSession(Simulation simulation, IEnumerable<MonsterDefinition> monsters)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        ArgumentNullException.ThrowIfNull(monsters);
        Simulation = simulation;
        MonsterDefinition[] catalog = SnapshotMonsterCatalog(monsters);
        _monsters = catalog.ToDictionary(monster => monster.Id, StringComparer.Ordinal);
        MonsterCatalogFingerprint = ComputeMonsterCatalogFingerprint(catalog);
    }

    internal static MonsterDefinition[] SnapshotMonsterCatalog(
        IEnumerable<MonsterDefinition> monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        MonsterDefinition[] catalog = monsters
            .Select(monster => CloneMonster(
                monster ?? throw new InvalidDataException("Monster catalog contains a null entry.")))
            .OrderBy(monster => monster.Id, StringComparer.Ordinal)
            .ToArray();
        if (catalog.Any(monster => string.IsNullOrWhiteSpace(monster.Id)) ||
            catalog.Select(monster => monster.Id).Distinct(StringComparer.Ordinal).Count() != catalog.Length)
        {
            throw new InvalidDataException("Monster catalog contains an empty or duplicate ID.");
        }
        return catalog;
    }

    internal static string ComputeMonsterCatalogFingerprint(
        IReadOnlyList<MonsterDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return Convert.ToHexString(
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(catalog)));
    }

    public void RegisterParty(PartyState party)
    {
        ArgumentNullException.ThrowIfNull(party);
        ValidateParty(party, allowActiveExpedition: false);
        if (!_parties.TryAdd(party.PartyId, CloneParty(party)))
            throw new ArgumentException($"Party '{party.PartyId}' is already registered.", nameof(party));
    }

    public PartyState? FindParty(string partyId) =>
        _parties.TryGetValue(partyId, out PartyState? party) ? CloneParty(party) : null;

    public ExpeditionRuntimeState? FindExpedition(string expeditionId) =>
        _expeditions.TryGetValue(expeditionId, out ExpeditionRuntimeState? expedition)
            ? CloneExpedition(expedition)
            : null;

    public ExpeditionReport? FindReport(string expeditionId) =>
        _reports.Where(report => report.ExpeditionId == expeditionId)
            .Select(CloneReport)
            .SingleOrDefault();

    /// <summary>依頼を受理し、パーティーを日0の出発状態へ置く。</summary>
    public string StartExpedition(ExpeditionOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        ValidateOrder(order);

        if (_expeditions.Values.Any(
                expedition => string.Equals(
                    expedition.Order.RequestId,
                    order.RequestId,
                    StringComparison.Ordinal)))
        {
            throw new ArgumentException($"Request '{order.RequestId}' has already been accepted.", nameof(order));
        }

        PartyState party = _parties[order.PartyId];
        string expeditionId = $"expedition-{_nextExpeditionNumber:D8}";
        _nextExpeditionNumber = checked(_nextExpeditionNumber + 1);

        ExpeditionOrder savedOrder = order with { Route = order.Route.ToArray() };
        long departedDay = Simulation.Timeline.ElapsedDays;
        var expedition = new ExpeditionRuntimeState
        {
            ExpeditionId = expeditionId,
            Order = savedOrder,
            Stage = ExpeditionStage.Outbound,
            CurrentRegionId = savedOrder.OriginRegionId,
            RouteIndex = 0,
            DepartedDay = departedDay,
        };

        _expeditions.Add(expeditionId, expedition);
        _parties[party.PartyId] = party with { ActiveExpeditionId = expeditionId };
        Record(
            departedDay,
            ExpeditionEventKind.Departed,
            ExpeditionEventCause.RequestAccepted,
            expedition,
            regionId: savedOrder.OriginRegionId);

        return expeditionId;
    }

    /// <summary>世界を先に1日進め、その日の遠征処理をID順で解決する。</summary>
    public void AdvanceDays(long days)
    {
        if (days < 0)
            throw new ArgumentOutOfRangeException(nameof(days), days, "Days must be non-negative.");

        for (long i = 0; i < days; i++)
        {
            Simulation.AdvanceDays(1);
            string[] activeIds = _expeditions.Values
                .Where(expedition => expedition.Stage is
                    ExpeditionStage.Outbound or ExpeditionStage.Searching or ExpeditionStage.Returning)
                .OrderBy(expedition => expedition.ExpeditionId, StringComparer.Ordinal)
                .Select(expedition => expedition.ExpeditionId)
                .ToArray();

            foreach (string expeditionId in activeIds)
                AdvanceExpeditionOneDay(expeditionId);
        }
    }

    internal CampaignSave CaptureSave() => new()
    {
        FormatVersion = CampaignSave.CurrentFormatVersion,
        Simulation = SimulationSave.Capture(Simulation),
        MonsterCatalogFingerprint = MonsterCatalogFingerprint,
        NextExpeditionNumber = _nextExpeditionNumber,
        NextEventSequence = _nextEventSequence,
        Parties = _parties.Values
            .OrderBy(party => party.PartyId, StringComparer.Ordinal)
            .Select(CloneParty)
            .ToArray(),
        Expeditions = _expeditions.Values
            .OrderBy(expedition => expedition.ExpeditionId, StringComparer.Ordinal)
            .Select(CloneExpedition)
            .ToArray(),
        Events = _events.ToArray(),
        Reports = _reports.Select(CloneReport).ToArray(),
    };

    internal void RestoreCampaignState(CampaignSave save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (_parties.Count != 0 || _expeditions.Count != 0 || _events.Count != 0 || _reports.Count != 0)
            throw new InvalidOperationException("Campaign state can only be restored into an empty session.");
        if (save.NextExpeditionNumber < 1 || save.NextEventSequence < 1)
            throw new InvalidDataException("Campaign sequence state is invalid.");

        _nextExpeditionNumber = save.NextExpeditionNumber;
        _nextEventSequence = save.NextEventSequence;

        foreach (PartyState party in save.Parties)
        {
            ValidateParty(party, allowActiveExpedition: true);
            if (!_parties.TryAdd(party.PartyId, CloneParty(party)))
                throw new InvalidDataException($"Party '{party.PartyId}' is duplicated in the save.");
        }

        foreach (ExpeditionRuntimeState expedition in save.Expeditions)
        {
            ValidateRestoredExpedition(expedition);
            if (!_expeditions.TryAdd(expedition.ExpeditionId, CloneExpedition(expedition)))
                throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' is duplicated in the save.");
        }

        foreach (PartyState party in _parties.Values)
        {
            if (party.ActiveExpeditionId is not null &&
                (!_expeditions.TryGetValue(party.ActiveExpeditionId, out ExpeditionRuntimeState? active) ||
                 active.Order.PartyId != party.PartyId ||
                 active.Stage is ExpeditionStage.Completed or ExpeditionStage.Lost))
            {
                throw new InvalidDataException($"Party '{party.PartyId}' has an invalid active expedition.");
            }
        }

        foreach (IGrouping<string, ExpeditionRuntimeState> activeGroup in _expeditions.Values
                     .Where(IsActive)
                     .GroupBy(expedition => expedition.Order.PartyId, StringComparer.Ordinal))
        {
            ExpeditionRuntimeState[] active = activeGroup.ToArray();
            if (active.Length != 1)
                throw new InvalidDataException($"Party '{activeGroup.Key}' has multiple active expeditions.");
            PartyState party = _parties[activeGroup.Key];
            if (party.ActiveExpeditionId != active[0].ExpeditionId ||
                party.CurrentRegionId != active[0].CurrentRegionId)
            {
                throw new InvalidDataException(
                    $"Party '{party.PartyId}' and expedition '{active[0].ExpeditionId}' disagree on active state.");
            }
        }

        _events.AddRange(save.Events);
        _reports.AddRange(save.Reports.Select(CloneReport));
        ValidateRestoredHistory();
    }

    private void AdvanceExpeditionOneDay(string expeditionId)
    {
        ExpeditionRuntimeState expedition = _expeditions[expeditionId];
        switch (expedition.Stage)
        {
            case ExpeditionStage.Outbound:
                TravelOutbound(expedition);
                break;
            case ExpeditionStage.Searching:
                ResolveEncounter(expedition);
                break;
            case ExpeditionStage.Returning:
                TravelHome(expedition);
                break;
        }
    }

    private void TravelOutbound(ExpeditionRuntimeState expedition)
    {
        int nextIndex = checked(expedition.RouteIndex + 1);
        if (nextIndex >= expedition.Order.Route.Length)
            throw new InvalidOperationException($"Expedition '{expedition.ExpeditionId}' exceeded its outbound route.");

        string nextRegionId = expedition.Order.Route[nextIndex];
        PartyState party = _parties[expedition.Order.PartyId];
        party = party with { CurrentRegionId = nextRegionId };
        expedition = expedition with
        {
            CurrentRegionId = nextRegionId,
            RouteIndex = nextIndex,
            Stage = nextIndex == expedition.Order.Route.Length - 1
                ? ExpeditionStage.Searching
                : ExpeditionStage.Outbound,
        };
        _parties[party.PartyId] = party;
        _expeditions[expedition.ExpeditionId] = expedition;

        long day = Simulation.Timeline.ElapsedDays;
        Record(
            day,
            ExpeditionEventKind.Travelled,
            ExpeditionEventCause.RouteTraversal,
            expedition,
            regionId: nextRegionId,
            routeLegIndex: nextIndex);
        if (expedition.Stage == ExpeditionStage.Searching)
        {
            Record(
                day,
                ExpeditionEventKind.Arrived,
                ExpeditionEventCause.TargetRegionReached,
                expedition,
                regionId: nextRegionId,
                routeLegIndex: nextIndex);
        }
    }

    private void ResolveEncounter(ExpeditionRuntimeState expedition)
    {
        PartyState party = _parties[expedition.Order.PartyId];
        Region region = Simulation.World.Map[expedition.Order.TargetRegionId];
        double population = region.CountOf(expedition.Order.TargetSpeciesId);
        MonsterDefinition[] candidates = population >= MinimumEncounterPopulation
            ? _monsters.Values
                .Where(monster => monster.SpeciesId == expedition.Order.TargetSpeciesId)
                .Where(CombatProfileFactory.CanCreate)
                .Where(monster => population >= Math.Max(MinimumEncounterPopulation, monster.MinRegionPopulation))
                .OrderBy(monster => monster.Id, StringComparer.Ordinal)
                .ToArray()
            : [];

        long day = Simulation.Timeline.ElapsedDays;
        if (candidates.Length == 0)
        {
            ExpeditionEventCause noEncounterCause = population < MinimumEncounterPopulation
                ? ExpeditionEventCause.TargetPopulationAbsent
                : ExpeditionEventCause.CombatFormUnavailable;
            expedition = expedition with
            {
                Stage = ExpeditionStage.Returning,
                BattleOutcome = ExpeditionBattleOutcome.NoEncounter,
                ResolvedDay = day,
            };
            _expeditions[expedition.ExpeditionId] = expedition;
            Record(
                day,
                ExpeditionEventKind.Encountered,
                noEncounterCause,
                expedition,
                regionId: region.Id,
                speciesId: expedition.Order.TargetSpeciesId,
                individualCount: 0.0);
            RecordReturnStarted(expedition, noEncounterCause);
            return;
        }

        GameRandom encounterRandom = Simulation.World.RandomStreams.PartyEncounter(party.PartyId);
        MonsterDefinition monster = encounterRandom.Pick(candidates);
        Record(
            day,
            ExpeditionEventKind.Encountered,
            ExpeditionEventCause.TargetPopulationPresent,
            expedition,
            regionId: region.Id,
            speciesId: monster.SpeciesId,
            monsterId: monster.Id,
            individualCount: 1.0);

        var enemies = new CombatantState?[PartyState.FormationSize];
        enemies[0] = CombatantState.Create(
            $"{expedition.ExpeditionId}:{monster.Id}:1",
            CombatProfileFactory.Create(monster));
        var request = new BattleRequest(
            expedition.ExpeditionId,
            party.Members,
            enemies,
            party.Morale,
            expedition.Order.Policy);
        BattleResult battle = BattleResolver.Resolve(
            request,
            Simulation.World.RandomStreams.PartyCombat(party.PartyId));
        int casualties = battle.Events.OfType<CombatantDownedEvent>().Count(
            combatant => combatant.Side == CombatSide.Adventurers);

        switch (battle.Outcome)
        {
            case BattleOutcome.AdventurersWon:
                ResolveVictory(expedition, monster, battle, casualties);
                break;
            case BattleOutcome.AdventurersRetreated:
                bool stalemate = battle.RetreatReason == RetreatReason.BattleStalemate;
                BeginReturnAfterBattle(
                    expedition,
                    monster,
                    battle,
                    casualties,
                    stalemate ? ExpeditionBattleOutcome.Stalemate : ExpeditionBattleOutcome.Retreated,
                    battle.RetreatReason switch
                    {
                        RetreatReason.MoraleBroken => ExpeditionEventCause.MoraleBroken,
                        RetreatReason.BattleStalemate => ExpeditionEventCause.CombatStalemate,
                        _ => ExpeditionEventCause.SurvivalPolicy,
                    });
                break;
            case BattleOutcome.EnemiesWon:
                ResolvePartyDefeat(expedition, monster, battle, casualties);
                break;
            default:
                throw new InvalidOperationException($"Unsupported battle outcome '{battle.Outcome}'.");
        }
    }

    private void ResolveVictory(
        ExpeditionRuntimeState expedition,
        MonsterDefinition monster,
        BattleResult battle,
        int casualties)
    {
        ExternalMortalityResult mortality = WorldPopulationEffects.ApplyExternalMortality(
            Simulation.World,
            expedition.Order.TargetRegionId,
            expedition.Order.TargetSpeciesId,
            requestedCount: 1.0);
        expedition = expedition with
        {
            Stage = ExpeditionStage.Returning,
            EncounterMonsterId = monster.Id,
            BattleOutcome = ExpeditionBattleOutcome.Victory,
            BattleRounds = battle.Rounds,
            Casualties = casualties,
            DefeatedCount = mortality.RemovedCount,
            BiomassReturned = mortality.BiomassReturned,
            Battle = battle,
            ResolvedDay = Simulation.Timeline.ElapsedDays,
        };
        _expeditions[expedition.ExpeditionId] = expedition;
        RecordBattleResolved(expedition, ExpeditionEventCause.ObjectiveCompleted);
        PartyState party = _parties[expedition.Order.PartyId];
        int moraleRecovered = party.Morale.RestoreRate(MoraleState.VictoryRecoverRate);
        if (moraleRecovered > 0)
        {
            Record(
                Simulation.Timeline.ElapsedDays,
                ExpeditionEventKind.MoraleChanged,
                ExpeditionEventCause.VictoryRally,
                expedition,
                regionId: expedition.CurrentRegionId,
                moraleDelta: moraleRecovered,
                moraleCurrent: party.Morale.Current,
                moraleMaximum: party.Morale.Max);
        }
        RecordReturnStarted(expedition, ExpeditionEventCause.ObjectiveCompleted);
    }

    private void BeginReturnAfterBattle(
        ExpeditionRuntimeState expedition,
        MonsterDefinition monster,
        BattleResult battle,
        int casualties,
        ExpeditionBattleOutcome outcome,
        ExpeditionEventCause cause)
    {
        expedition = expedition with
        {
            Stage = ExpeditionStage.Returning,
            EncounterMonsterId = monster.Id,
            BattleOutcome = outcome,
            BattleRounds = battle.Rounds,
            Casualties = casualties,
            Battle = battle,
            ResolvedDay = Simulation.Timeline.ElapsedDays,
        };
        _expeditions[expedition.ExpeditionId] = expedition;
        RecordBattleResolved(expedition, cause);
        RecordReturnStarted(expedition, cause);
    }

    private void ResolvePartyDefeat(
        ExpeditionRuntimeState expedition,
        MonsterDefinition monster,
        BattleResult battle,
        int casualties)
    {
        expedition = expedition with
        {
            Stage = ExpeditionStage.Lost,
            EncounterMonsterId = monster.Id,
            BattleOutcome = ExpeditionBattleOutcome.Defeat,
            BattleRounds = battle.Rounds,
            Casualties = casualties,
            Battle = battle,
            ResolvedDay = Simulation.Timeline.ElapsedDays,
        };
        _expeditions[expedition.ExpeditionId] = expedition;
        PartyState party = _parties[expedition.Order.PartyId];
        _parties[party.PartyId] = party with { ActiveExpeditionId = null };
        RecordBattleResolved(expedition, ExpeditionEventCause.PartyDefeated);
        Record(
            Simulation.Timeline.ElapsedDays,
            ExpeditionEventKind.PartyLost,
            ExpeditionEventCause.PartyDefeated,
            expedition,
            regionId: expedition.CurrentRegionId,
            speciesId: expedition.Order.TargetSpeciesId,
            monsterId: monster.Id,
            rounds: battle.Rounds,
            casualties: casualties);
    }

    private void TravelHome(ExpeditionRuntimeState expedition)
    {
        int nextIndex = checked(expedition.RouteIndex - 1);
        if (nextIndex < 0)
            throw new InvalidOperationException($"Expedition '{expedition.ExpeditionId}' exceeded its return route.");

        string nextRegionId = expedition.Order.Route[nextIndex];
        PartyState party = _parties[expedition.Order.PartyId];
        party = party with { CurrentRegionId = nextRegionId };
        expedition = expedition with
        {
            CurrentRegionId = nextRegionId,
            RouteIndex = nextIndex,
        };

        long day = Simulation.Timeline.ElapsedDays;
        Record(
            day,
            ExpeditionEventKind.Travelled,
            ExpeditionEventCause.ReturnRouteTraversal,
            expedition,
            regionId: nextRegionId,
            routeLegIndex: nextIndex);

        if (nextIndex == 0)
        {
            expedition = expedition with
            {
                Stage = ExpeditionStage.Completed,
                ReturnedDay = day,
            };
            party = party with { ActiveExpeditionId = null };
            _reports.Add(CreateReport(expedition));
            Record(
                day,
                ExpeditionEventKind.Returned,
                ExpeditionEventCause.ReturnRouteCompleted,
                expedition,
                regionId: nextRegionId,
                speciesId: expedition.Order.TargetSpeciesId,
                monsterId: expedition.EncounterMonsterId,
                individualCount: expedition.DefeatedCount,
                biomass: expedition.BiomassReturned,
                rounds: expedition.BattleRounds,
                casualties: expedition.Casualties);
        }

        _parties[party.PartyId] = party;
        _expeditions[expedition.ExpeditionId] = expedition;
    }

    private void RecordBattleResolved(ExpeditionRuntimeState expedition, ExpeditionEventCause cause) =>
        Record(
            Simulation.Timeline.ElapsedDays,
            ExpeditionEventKind.BattleResolved,
            cause,
            expedition,
            regionId: expedition.CurrentRegionId,
            speciesId: expedition.Order.TargetSpeciesId,
            monsterId: expedition.EncounterMonsterId,
            individualCount: expedition.DefeatedCount,
            biomass: expedition.BiomassReturned,
            rounds: expedition.BattleRounds,
            casualties: expedition.Casualties);

    private void RecordReturnStarted(ExpeditionRuntimeState expedition, ExpeditionEventCause cause) =>
        Record(
            Simulation.Timeline.ElapsedDays,
            ExpeditionEventKind.ReturnStarted,
            cause,
            expedition,
            regionId: expedition.CurrentRegionId,
            speciesId: expedition.Order.TargetSpeciesId,
            monsterId: expedition.EncounterMonsterId,
            individualCount: expedition.DefeatedCount,
            biomass: expedition.BiomassReturned,
            rounds: expedition.BattleRounds,
            casualties: expedition.Casualties);

    private void Record(
        long day,
        ExpeditionEventKind kind,
        ExpeditionEventCause cause,
        ExpeditionRuntimeState expedition,
        string? regionId = null,
        string? speciesId = null,
        string? monsterId = null,
        int? routeLegIndex = null,
        double? individualCount = null,
        double? biomass = null,
        int? rounds = null,
        int? casualties = null,
        int? moraleDelta = null,
        int? moraleCurrent = null,
        int? moraleMaximum = null)
    {
        _events.Add(new ExpeditionTruthEvent(
            _nextEventSequence++,
            day,
            kind,
            cause,
            new ExpeditionEventSubject(
                expedition.ExpeditionId,
                expedition.Order.PartyId,
                regionId,
                speciesId,
                monsterId),
            new ExpeditionEventMetrics(
                routeLegIndex,
                individualCount,
                biomass,
                rounds,
                casualties,
                moraleDelta,
                moraleCurrent,
                moraleMaximum)));
    }

    private void ValidateOrder(ExpeditionOrder order)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(order.RequestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(order.PartyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(order.OriginRegionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(order.TargetRegionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(order.TargetSpeciesId);
        ArgumentNullException.ThrowIfNull(order.Route);
        if (!Enum.IsDefined(order.Policy))
            throw new ArgumentOutOfRangeException(nameof(order), "Expedition policy is not supported.");
        if (!_parties.TryGetValue(order.PartyId, out PartyState? party))
            throw new ArgumentException($"Party '{order.PartyId}' is not registered.", nameof(order));
        if (party.ActiveExpeditionId is not null)
            throw new InvalidOperationException($"Party '{party.PartyId}' is already on an expedition.");
        if (!party.Members.Any(member => member is { IsAlive: true }))
            throw new InvalidOperationException($"Party '{party.PartyId}' has no living combatants.");
        if (party.CurrentRegionId != order.OriginRegionId)
            throw new ArgumentException("The party is not at the requested origin.", nameof(order));
        if (order.Route.Length < 2 || order.Route[0] != order.OriginRegionId || order.Route[^1] != order.TargetRegionId)
            throw new ArgumentException("The route must begin at the origin and end at the target.", nameof(order));
        if (order.Route.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("The route contains an empty region ID.", nameof(order));
        if (Simulation.World.FindSpecies(order.TargetSpeciesId) is null)
            throw new ArgumentException($"Species '{order.TargetSpeciesId}' does not exist.", nameof(order));

        for (int index = 0; index < order.Route.Length; index++)
        {
            Region current = Simulation.World.Map.Find(order.Route[index])
                ?? throw new ArgumentException($"Route region '{order.Route[index]}' does not exist.", nameof(order));
            if (index == order.Route.Length - 1)
                continue;

            string next = order.Route[index + 1];
            RegionLink? link = current.Links.SingleOrDefault(candidate => candidate.To == next);
            if (link is null || link.Passage != PassageKind.Land)
            {
                throw new ArgumentException(
                    $"Route leg '{current.Id}' -> '{next}' is not a land passage.",
                    nameof(order));
            }
        }
    }

    private void ValidateParty(PartyState party, bool allowActiveExpedition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(party.PartyId);
        if (party.PartyId.Contains(':'))
            throw new InvalidDataException("A party ID cannot contain ':'.");
        ArgumentException.ThrowIfNullOrWhiteSpace(party.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(party.HomeRegionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(party.CurrentRegionId);
        ArgumentNullException.ThrowIfNull(party.Members);
        ArgumentNullException.ThrowIfNull(party.Morale);
        if (party.Members.Length != PartyState.FormationSize || party.Members.All(member => member is null))
            throw new InvalidDataException("A party must have a six-slot formation with at least one member.");
        if (party.Members.OfType<CombatantState>()
                .Select(member => member.CombatantId)
                .Distinct(StringComparer.Ordinal)
                .Count() != party.Members.Count(member => member is not null))
        {
            throw new InvalidDataException($"Party '{party.PartyId}' contains duplicate combatant IDs.");
        }
        if (Simulation.World.Map.Find(party.HomeRegionId) is null ||
            Simulation.World.Map.Find(party.CurrentRegionId) is null)
            throw new InvalidDataException($"Party '{party.PartyId}' refers to an unknown region.");
        if (allowActiveExpedition && party.ActiveExpeditionId is not null &&
            !party.Members.Any(member => member is { IsAlive: true }))
        {
            throw new InvalidDataException($"Active party '{party.PartyId}' has no living combatants.");
        }
        if (!allowActiveExpedition && party.ActiveExpeditionId is not null)
            throw new InvalidDataException("A newly registered party cannot already have an active expedition.");
    }

    private void ValidateRestoredExpedition(ExpeditionRuntimeState expedition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expedition.ExpeditionId);
        ArgumentNullException.ThrowIfNull(expedition.Order);
        ArgumentException.ThrowIfNullOrWhiteSpace(expedition.Order.RequestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expedition.Order.PartyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expedition.Order.OriginRegionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expedition.Order.TargetRegionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expedition.Order.TargetSpeciesId);
        if (!Enum.IsDefined(expedition.Stage) ||
            !Enum.IsDefined(expedition.BattleOutcome) ||
            !Enum.IsDefined(expedition.Order.Policy))
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' contains an unknown enum value.");
        if (!_parties.ContainsKey(expedition.Order.PartyId))
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' refers to an unknown party.");
        if (expedition.Order.Route is null || expedition.Order.Route.Length < 2 ||
            expedition.RouteIndex < 0 || expedition.RouteIndex >= expedition.Order.Route.Length ||
            expedition.Order.Route[expedition.RouteIndex] != expedition.CurrentRegionId)
        {
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' has an invalid route position.");
        }
        if (expedition.Order.Route[0] != expedition.Order.OriginRegionId ||
            expedition.Order.Route[^1] != expedition.Order.TargetRegionId ||
            Simulation.World.FindSpecies(expedition.Order.TargetSpeciesId) is null)
        {
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' has an invalid objective or route.");
        }
        for (int index = 0; index < expedition.Order.Route.Length - 1; index++)
        {
            Region current = Simulation.World.Map.Find(expedition.Order.Route[index])
                ?? throw new InvalidDataException(
                    $"Expedition '{expedition.ExpeditionId}' refers to an unknown route region.");
            RegionLink? link = current.Links.SingleOrDefault(candidate =>
                candidate.To == expedition.Order.Route[index + 1]);
            if (link is null || link.Passage != PassageKind.Land)
                throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' has an invalid route leg.");
        }
        if (expedition.DepartedDay < 0 || expedition.DepartedDay > Simulation.Timeline.ElapsedDays ||
            expedition.ResolvedDay > Simulation.Timeline.ElapsedDays ||
            expedition.ReturnedDay > Simulation.Timeline.ElapsedDays ||
            expedition.ResolvedDay is { } resolvedDay && resolvedDay < expedition.DepartedDay ||
            expedition.ReturnedDay is { } returnedDay &&
            (expedition.ResolvedDay is null || returnedDay < expedition.ResolvedDay.Value))
        {
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' has an invalid date.");
        }
        if (expedition.Stage == ExpeditionStage.Completed && expedition.ReturnedDay is null)
            throw new InvalidDataException($"Completed expedition '{expedition.ExpeditionId}' has no return date.");
        if (expedition.Stage == ExpeditionStage.Lost && expedition.ReturnedDay is not null)
            throw new InvalidDataException($"Lost expedition '{expedition.ExpeditionId}' has a return date.");

        int lastRouteIndex = expedition.Order.Route.Length - 1;
        bool stageIsValid = expedition.Stage switch
        {
            ExpeditionStage.Outbound =>
                expedition.RouteIndex < lastRouteIndex &&
                expedition.ResolvedDay is null &&
                expedition.ReturnedDay is null &&
                expedition.BattleOutcome == ExpeditionBattleOutcome.Pending,
            ExpeditionStage.Searching =>
                expedition.RouteIndex == lastRouteIndex &&
                expedition.ResolvedDay is null &&
                expedition.ReturnedDay is null &&
                expedition.BattleOutcome == ExpeditionBattleOutcome.Pending,
            ExpeditionStage.Returning =>
                expedition.RouteIndex > 0 &&
                expedition.ResolvedDay is not null &&
                expedition.ReturnedDay is null &&
                expedition.BattleOutcome is not (ExpeditionBattleOutcome.Pending or ExpeditionBattleOutcome.Defeat),
            ExpeditionStage.Completed =>
                expedition.RouteIndex == 0 &&
                expedition.ResolvedDay is not null &&
                expedition.ReturnedDay is not null &&
                expedition.BattleOutcome is not (ExpeditionBattleOutcome.Pending or ExpeditionBattleOutcome.Defeat),
            ExpeditionStage.Lost =>
                expedition.RouteIndex == lastRouteIndex &&
                expedition.ResolvedDay is not null &&
                expedition.ReturnedDay is null &&
                expedition.BattleOutcome == ExpeditionBattleOutcome.Defeat &&
                expedition.Battle is not null,
            _ => false,
        };
        if (!stageIsValid)
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' has an inconsistent stage.");
        ValidateRestoredOutcome(expedition);
    }

    private void ValidateRestoredOutcome(ExpeditionRuntimeState expedition)
    {
        if (expedition.BattleRounds < 0 || expedition.Casualties < 0 ||
            !double.IsFinite(expedition.DefeatedCount) || expedition.DefeatedCount < 0.0 ||
            !double.IsFinite(expedition.BiomassReturned) || expedition.BiomassReturned < 0.0)
        {
            throw new InvalidDataException($"Expedition '{expedition.ExpeditionId}' has invalid result metrics.");
        }

        BattleResult? battle = expedition.Battle;
        if (battle is null)
        {
            bool noBattleIsValid =
                (expedition.BattleOutcome is ExpeditionBattleOutcome.Pending or ExpeditionBattleOutcome.NoEncounter) &&
                expedition.EncounterMonsterId is null &&
                expedition.BattleRounds == 0 &&
                expedition.Casualties == 0 &&
                expedition.DefeatedCount == 0.0 &&
                expedition.BiomassReturned == 0.0;
            if (!noBattleIsValid)
            {
                throw new InvalidDataException(
                    $"Expedition '{expedition.ExpeditionId}' has an outcome without a matching battle.");
            }
            return;
        }

        if (string.IsNullOrWhiteSpace(expedition.EncounterMonsterId) ||
            !_monsters.TryGetValue(expedition.EncounterMonsterId, out MonsterDefinition? monster) ||
            monster.SpeciesId != expedition.Order.TargetSpeciesId)
        {
            throw new InvalidDataException(
                $"Expedition '{expedition.ExpeditionId}' has an invalid encountered monster.");
        }
        if (battle.Combatants is null || battle.Events is null ||
            battle.BattleId != expedition.ExpeditionId ||
            !Enum.IsDefined(battle.Outcome) || !Enum.IsDefined(battle.RetreatReason) ||
            battle.Rounds < 1 || battle.Actions < 1 ||
            battle.Rounds != expedition.BattleRounds ||
            battle.MaxMorale < 1 || battle.Morale < 0 || battle.Morale > battle.MaxMorale)
        {
            throw new InvalidDataException(
                $"Expedition '{expedition.ExpeditionId}' has an inconsistent battle result.");
        }

        int casualties = battle.Events.OfType<CombatantDownedEvent>()
            .Count(entry => entry.Side == CombatSide.Adventurers);
        BattleEndedEvent? ending = battle.Events.OfType<BattleEndedEvent>().LastOrDefault();
        if (!BattleEvidenceIsConsistent(battle) ||
            casualties != expedition.Casualties ||
            ending is null || ending.Outcome != battle.Outcome || ending.RetreatReason != battle.RetreatReason)
        {
            throw new InvalidDataException(
                $"Expedition '{expedition.ExpeditionId}' battle evidence does not match its summary.");
        }

        bool resultIsValid = expedition.BattleOutcome switch
        {
            ExpeditionBattleOutcome.Victory =>
                battle.Outcome == BattleOutcome.AdventurersWon &&
                battle.RetreatReason == RetreatReason.None &&
                expedition.DefeatedCount == 1.0 &&
                BiomassMatchesTargetSpecies(expedition),
            ExpeditionBattleOutcome.Retreated =>
                battle.Outcome == BattleOutcome.AdventurersRetreated &&
                battle.RetreatReason is RetreatReason.MoraleBroken or RetreatReason.SurvivalPolicy &&
                expedition.DefeatedCount == 0.0 && expedition.BiomassReturned == 0.0,
            ExpeditionBattleOutcome.Stalemate =>
                battle.Outcome == BattleOutcome.AdventurersRetreated &&
                battle.RetreatReason == RetreatReason.BattleStalemate &&
                expedition.DefeatedCount == 0.0 && expedition.BiomassReturned == 0.0,
            ExpeditionBattleOutcome.Defeat =>
                battle.Outcome == BattleOutcome.EnemiesWon &&
                battle.RetreatReason == RetreatReason.None &&
                expedition.DefeatedCount == 0.0 && expedition.BiomassReturned == 0.0,
            _ => false,
        };
        if (!resultIsValid)
        {
            throw new InvalidDataException(
                $"Expedition '{expedition.ExpeditionId}' battle outcome is inconsistent.");
        }
    }

    private bool BiomassMatchesTargetSpecies(ExpeditionRuntimeState expedition)
    {
        var species = Simulation.World.FindSpecies(expedition.Order.TargetSpeciesId)
            ?? throw new InvalidDataException(
                $"Expedition '{expedition.ExpeditionId}' target species is missing.");
        double expected = expedition.DefeatedCount * species.UnitMass;
        double tolerance = Math.Max(1e-9, Math.Abs(expected) * 1e-12);
        return Math.Abs(expedition.BiomassReturned - expected) <= tolerance;
    }

    private static bool BattleEvidenceIsConsistent(BattleResult battle)
    {
        if (battle.Combatants.Length == 0 || battle.Events.Length == 0 ||
            battle.Combatants.Any(combatant => combatant is null) ||
            battle.Events.Any(entry => entry is null))
            return false;

        CombatantSnapshot[] combatants = battle.Combatants;
        if (combatants.Any(combatant =>
                string.IsNullOrWhiteSpace(combatant.CombatantId) ||
                string.IsNullOrWhiteSpace(combatant.ProfileId) ||
                !Enum.IsDefined(combatant.Side) ||
                combatant.Slot is < 0 or >= PartyState.FormationSize ||
                combatant.MaxHp < 1 ||
                combatant.CurrentHp < 0 || combatant.CurrentHp > combatant.MaxHp ||
                combatant.IsAlive != (combatant.CurrentHp > 0)) ||
            combatants.Select(combatant => combatant.CombatantId)
                .Distinct(StringComparer.Ordinal).Count() != combatants.Length ||
            !combatants.Any(combatant => combatant.Side == CombatSide.Adventurers) ||
            !combatants.Any(combatant => combatant.Side == CombatSide.Enemies))
        {
            return false;
        }

        Dictionary<string, CombatantSnapshot> byId = combatants.ToDictionary(
            combatant => combatant.CombatantId,
            StringComparer.Ordinal);
        AttackResolvedEvent[] attacks = battle.Events.OfType<AttackResolvedEvent>().ToArray();
        if (attacks.Length != battle.Actions ||
            battle.Events.OfType<BattleStartedEvent>().Count() != 1 ||
            battle.Events.OfType<BattleEndedEvent>().Count() != 1)
            return false;

        foreach (AttackResolvedEvent attack in attacks)
        {
            if (!byId.TryGetValue(attack.ActorId, out CombatantSnapshot? actor) ||
                !byId.TryGetValue(attack.TargetId, out CombatantSnapshot? target) ||
                actor.Side != attack.ActorSide || actor.Side == target.Side ||
                !Enum.IsDefined(attack.ActorSide) || !Enum.IsDefined(attack.AttackKind) ||
                attack.Round is < 1 || attack.Round > battle.Rounds ||
                attack.ActionIndex is < 1 || attack.ActionIndex > battle.Actions ||
                attack.HitRoll is < 1 or > QudCombatRules.HitDie ||
                attack.Penetrations < 0 || attack.Damage < 0 ||
                attack.TargetHpBefore < 0 || attack.TargetHpAfter < 0 ||
                attack.TargetHpAfter > attack.TargetHpBefore)
            {
                return false;
            }
        }

        foreach (CombatantDownedEvent downed in battle.Events.OfType<CombatantDownedEvent>())
        {
            if (!byId.TryGetValue(downed.CombatantId, out CombatantSnapshot? combatant) ||
                combatant.Side != downed.Side || !Enum.IsDefined(downed.Side))
                return false;
        }
        return true;
    }

    private bool StructuredEventIsConsistent(
        ExpeditionTruthEvent entry,
        ExpeditionRuntimeState expedition)
    {
        ExpeditionEventSubject subject = entry.Subject;
        ExpeditionEventMetrics metrics = entry.Metrics;
        if (entry.Day < expedition.DepartedDay ||
            expedition.ReturnedDay is { } returnedDay && entry.Day > returnedDay ||
            subject.ExpeditionId != expedition.ExpeditionId ||
            subject.PartyId != expedition.Order.PartyId ||
            subject.RegionId is not null && Simulation.World.Map.Find(subject.RegionId) is null ||
            subject.SpeciesId is not null && Simulation.World.FindSpecies(subject.SpeciesId) is null ||
            subject.MonsterId is not null && !_monsters.ContainsKey(subject.MonsterId) ||
            !NullableQuantityIsValid(metrics.IndividualCount) ||
            !NullableQuantityIsValid(metrics.Biomass) ||
            metrics.RouteLegIndex is < 0 || metrics.Rounds is < 0 || metrics.Casualties is < 0)
        {
            return false;
        }

        bool subjectIsTarget = subject.RegionId == expedition.Order.TargetRegionId &&
                               subject.SpeciesId == expedition.Order.TargetSpeciesId &&
                               subject.MonsterId == expedition.EncounterMonsterId;
        return entry.Kind switch
        {
            ExpeditionEventKind.Departed =>
                entry.Cause == ExpeditionEventCause.RequestAccepted &&
                entry.Day == expedition.DepartedDay &&
                subject.RegionId == expedition.Order.OriginRegionId &&
                subject.SpeciesId is null && subject.MonsterId is null &&
                MetricsAreEmpty(metrics),
            ExpeditionEventKind.Travelled =>
                TravelEventIsConsistent(entry, expedition),
            ExpeditionEventKind.Arrived =>
                entry.Cause == ExpeditionEventCause.TargetRegionReached &&
                subject.RegionId == expedition.Order.TargetRegionId &&
                subject.SpeciesId is null && subject.MonsterId is null &&
                metrics.RouteLegIndex == expedition.Order.Route.Length - 1 &&
                MetricsContainOnlyRouteLeg(metrics),
            ExpeditionEventKind.Encountered =>
                EncounterEventIsConsistent(entry, expedition),
            ExpeditionEventKind.BattleResolved =>
                expedition.Battle is not null && expedition.ResolvedDay == entry.Day &&
                subjectIsTarget && CauseMatchesOutcome(entry.Cause, expedition) &&
                SummaryMetricsMatch(metrics, expedition),
            ExpeditionEventKind.MoraleChanged =>
                expedition.BattleOutcome == ExpeditionBattleOutcome.Victory &&
                expedition.ResolvedDay == entry.Day &&
                entry.Cause == ExpeditionEventCause.VictoryRally &&
                subject.RegionId == expedition.Order.TargetRegionId &&
                subject.SpeciesId is null && subject.MonsterId is null &&
                MoraleMetricsAreValid(metrics),
            ExpeditionEventKind.ReturnStarted =>
                expedition.BattleOutcome is not (ExpeditionBattleOutcome.Pending or ExpeditionBattleOutcome.Defeat) &&
                expedition.ResolvedDay == entry.Day && subjectIsTarget &&
                CauseMatchesOutcome(entry.Cause, expedition) &&
                SummaryMetricsMatch(metrics, expedition),
            ExpeditionEventKind.Returned =>
                expedition.Stage == ExpeditionStage.Completed &&
                expedition.ReturnedDay == entry.Day &&
                entry.Cause == ExpeditionEventCause.ReturnRouteCompleted &&
                subject.RegionId == expedition.Order.OriginRegionId &&
                subject.SpeciesId == expedition.Order.TargetSpeciesId &&
                subject.MonsterId == expedition.EncounterMonsterId &&
                SummaryMetricsMatch(metrics, expedition),
            ExpeditionEventKind.PartyLost =>
                expedition.Stage == ExpeditionStage.Lost &&
                expedition.BattleOutcome == ExpeditionBattleOutcome.Defeat &&
                expedition.ResolvedDay == entry.Day &&
                entry.Cause == ExpeditionEventCause.PartyDefeated && subjectIsTarget &&
                LostMetricsMatch(metrics, expedition),
            _ => false,
        };
    }

    private static bool TravelEventIsConsistent(
        ExpeditionTruthEvent entry,
        ExpeditionRuntimeState expedition)
    {
        if (entry.Metrics.RouteLegIndex is not int leg ||
            leg < 0 || leg >= expedition.Order.Route.Length ||
            entry.Subject.RegionId != expedition.Order.Route[leg] ||
            entry.Subject.SpeciesId is not null || entry.Subject.MonsterId is not null ||
            !MetricsContainOnlyRouteLeg(entry.Metrics))
            return false;

        return entry.Cause switch
        {
            ExpeditionEventCause.RouteTraversal => leg > 0,
            ExpeditionEventCause.ReturnRouteTraversal => leg < expedition.Order.Route.Length - 1,
            _ => false,
        };
    }

    private static bool EncounterEventIsConsistent(
        ExpeditionTruthEvent entry,
        ExpeditionRuntimeState expedition)
    {
        ExpeditionEventMetrics metrics = entry.Metrics;
        if (expedition.ResolvedDay != entry.Day ||
            entry.Subject.RegionId != expedition.Order.TargetRegionId ||
            entry.Subject.SpeciesId != expedition.Order.TargetSpeciesId ||
            metrics.RouteLegIndex is not null || metrics.Biomass is not null ||
            metrics.Rounds is not null || metrics.Casualties is not null ||
            metrics.MoraleDelta is not null || metrics.MoraleCurrent is not null ||
            metrics.MoraleMaximum is not null)
            return false;

        return entry.Cause switch
        {
            ExpeditionEventCause.TargetPopulationPresent =>
                entry.Subject.MonsterId == expedition.EncounterMonsterId &&
                expedition.Battle is not null && metrics.IndividualCount == 1.0,
            ExpeditionEventCause.TargetPopulationAbsent or ExpeditionEventCause.CombatFormUnavailable =>
                entry.Subject.MonsterId is null &&
                expedition.BattleOutcome == ExpeditionBattleOutcome.NoEncounter &&
                metrics.IndividualCount == 0.0,
            _ => false,
        };
    }

    private static bool CauseMatchesOutcome(
        ExpeditionEventCause cause,
        ExpeditionRuntimeState expedition) => expedition.BattleOutcome switch
    {
        ExpeditionBattleOutcome.Victory => cause == ExpeditionEventCause.ObjectiveCompleted,
        ExpeditionBattleOutcome.Retreated when expedition.Battle?.RetreatReason == RetreatReason.MoraleBroken =>
            cause == ExpeditionEventCause.MoraleBroken,
        ExpeditionBattleOutcome.Retreated => cause == ExpeditionEventCause.SurvivalPolicy,
        ExpeditionBattleOutcome.Stalemate => cause == ExpeditionEventCause.CombatStalemate,
        ExpeditionBattleOutcome.Defeat => cause == ExpeditionEventCause.PartyDefeated,
        ExpeditionBattleOutcome.NoEncounter =>
            cause is ExpeditionEventCause.TargetPopulationAbsent or ExpeditionEventCause.CombatFormUnavailable,
        _ => false,
    };

    private static bool SummaryMetricsMatch(
        ExpeditionEventMetrics metrics,
        ExpeditionRuntimeState expedition) =>
        metrics.RouteLegIndex is null &&
        metrics.IndividualCount == expedition.DefeatedCount &&
        metrics.Biomass == expedition.BiomassReturned &&
        metrics.Rounds == expedition.BattleRounds &&
        metrics.Casualties == expedition.Casualties &&
        metrics.MoraleDelta is null && metrics.MoraleCurrent is null && metrics.MoraleMaximum is null;

    private static bool LostMetricsMatch(
        ExpeditionEventMetrics metrics,
        ExpeditionRuntimeState expedition) =>
        metrics.RouteLegIndex is null && metrics.IndividualCount is null && metrics.Biomass is null &&
        metrics.Rounds == expedition.BattleRounds && metrics.Casualties == expedition.Casualties &&
        metrics.MoraleDelta is null && metrics.MoraleCurrent is null && metrics.MoraleMaximum is null;

    private static bool MoraleMetricsAreValid(ExpeditionEventMetrics metrics) =>
        metrics.RouteLegIndex is null && metrics.IndividualCount is null && metrics.Biomass is null &&
        metrics.Rounds is null && metrics.Casualties is null &&
        metrics.MoraleDelta is > 0 && metrics.MoraleCurrent is >= 0 &&
        metrics.MoraleMaximum is > 0 && metrics.MoraleCurrent <= metrics.MoraleMaximum;

    private static bool MetricsContainOnlyRouteLeg(ExpeditionEventMetrics metrics) =>
        metrics.IndividualCount is null && metrics.Biomass is null && metrics.Rounds is null &&
        metrics.Casualties is null && metrics.MoraleDelta is null &&
        metrics.MoraleCurrent is null && metrics.MoraleMaximum is null;

    private static bool MetricsAreEmpty(ExpeditionEventMetrics metrics) =>
        metrics.RouteLegIndex is null && MetricsContainOnlyRouteLeg(metrics);

    private static bool NullableQuantityIsValid(double? value) =>
        value is null || double.IsFinite(value.Value) && value.Value >= 0.0;

    private void ValidateRestoredHistory()
    {
        if (_expeditions.Values
                .GroupBy(expedition => expedition.Order.RequestId, StringComparer.Ordinal)
                .Any(group => group.Count() != 1))
            throw new InvalidDataException("Campaign contains duplicate request IDs.");
        foreach (ExpeditionTruthEvent entry in _events)
        {
            if (entry is null || entry.Subject is null || entry.Metrics is null ||
                !Enum.IsDefined(entry.Kind) || !Enum.IsDefined(entry.Cause) ||
                !_expeditions.TryGetValue(
                    entry.Subject.ExpeditionId,
                    out ExpeditionRuntimeState? expedition) ||
                !StructuredEventIsConsistent(entry, expedition))
                throw new InvalidDataException("Campaign contains an invalid structured event.");
        }
        if (_events.Any(entry => entry.Sequence < 1 || entry.Day < 0 ||
                                 entry.Day > Simulation.Timeline.ElapsedDays ||
                                 !_expeditions.TryGetValue(entry.Subject.ExpeditionId, out ExpeditionRuntimeState? expedition) ||
                                 expedition.Order.PartyId != entry.Subject.PartyId) ||
            _events.Select(entry => entry.Sequence).Distinct().Count() != _events.Count ||
            !_events.Select(entry => entry.Sequence).SequenceEqual(
                _events.Select(entry => entry.Sequence).Order()) ||
            !_events.Select(entry => entry.Day).SequenceEqual(
                _events.Select(entry => entry.Day).Order()) ||
            (_events.Count > 0 && _nextEventSequence <= _events.Max(entry => entry.Sequence)))
        {
            throw new InvalidDataException("Campaign event sequence is invalid.");
        }
        if (_reports.Select(report => report.ExpeditionId).Distinct(StringComparer.Ordinal).Count() != _reports.Count)
            throw new InvalidDataException("Campaign reports contain duplicate expedition IDs.");
        foreach (ExpeditionReport report in _reports)
        {
            if (!_expeditions.TryGetValue(report.ExpeditionId, out ExpeditionRuntimeState? expedition) ||
                expedition.Stage != ExpeditionStage.Completed ||
                report.RequestId != expedition.Order.RequestId ||
                report.PartyId != expedition.Order.PartyId ||
                report.TargetRegionId != expedition.Order.TargetRegionId ||
                report.TargetSpeciesId != expedition.Order.TargetSpeciesId ||
                report.MonsterId != expedition.EncounterMonsterId ||
                report.Outcome != expedition.BattleOutcome ||
                report.DefeatedCount != expedition.DefeatedCount ||
                report.BiomassReturned != expedition.BiomassReturned ||
                report.Rounds != expedition.BattleRounds ||
                report.Casualties != expedition.Casualties ||
                report.DepartedDay != expedition.DepartedDay ||
                report.ReturnedDay != expedition.ReturnedDay ||
                report.Route is null ||
                !report.Route.SequenceEqual(expedition.Order.Route, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Report '{report.ExpeditionId}' has no completed expedition.");
            }
        }
        foreach (ExpeditionRuntimeState completed in _expeditions.Values
                     .Where(expedition => expedition.Stage == ExpeditionStage.Completed))
        {
            if (_reports.Count(report => report.ExpeditionId == completed.ExpeditionId) != 1)
                throw new InvalidDataException($"Completed expedition '{completed.ExpeditionId}' has no unique report.");
        }

        int maximumExpeditionNumber = 0;
        foreach (string expeditionId in _expeditions.Keys)
        {
            const string prefix = "expedition-";
            if (!expeditionId.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(expeditionId[prefix.Length..], out int number) ||
                number < 1)
                throw new InvalidDataException($"Expedition ID '{expeditionId}' is invalid.");
            maximumExpeditionNumber = Math.Max(maximumExpeditionNumber, number);
        }
        if (_nextExpeditionNumber <= maximumExpeditionNumber)
            throw new InvalidDataException("Campaign expedition sequence is not ahead of existing IDs.");
    }

    private static bool IsActive(ExpeditionRuntimeState expedition) => expedition.Stage is
        ExpeditionStage.Outbound or ExpeditionStage.Searching or ExpeditionStage.Returning;

    private static PartyState CloneParty(PartyState party) => party with
    {
        Members = party.Members
            .Select(member => member is null
                ? null
                : new CombatantState(
                    member.CombatantId,
                    member.Profile,
                    member.MaxHp,
                    member.CurrentHp))
            .ToArray(),
        Morale = new MoraleState(party.Morale.Max, party.Morale.Current),
    };

    private static ExpeditionRuntimeState CloneExpedition(ExpeditionRuntimeState expedition) => expedition with
    {
        Order = expedition.Order with { Route = expedition.Order.Route.ToArray() },
        Battle = expedition.Battle is null
            ? null
            : expedition.Battle with
            {
                Combatants = expedition.Battle.Combatants.ToArray(),
                Events = expedition.Battle.Events.ToArray(),
            },
    };

    private static ExpeditionReport CloneReport(ExpeditionReport report) => report with
    {
        Route = report.Route.ToArray(),
    };

    private static MonsterDefinition CloneMonster(MonsterDefinition monster) => new()
    {
        Id = monster.Id,
        Name = monster.Name,
        SpeciesId = monster.SpeciesId,
        Caste = monster.Caste,
        MinRegionPopulation = monster.MinRegionPopulation,
        Exp = monster.Exp,
        Threat = monster.Threat,
        Stats = monster.Stats is null
            ? null
            : new CombatAttributesDefinition
            {
                Vitality = monster.Stats.Vitality,
                Mental = monster.Stats.Mental,
                Strength = monster.Stats.Strength,
                Agility = monster.Stats.Agility,
                Intelligence = monster.Stats.Intelligence,
                Constitution = monster.Stats.Constitution,
            },
        NaturalAttack = monster.NaturalAttack is null
            ? null
            : new NaturalAttackDefinition
            {
                AttackKind = monster.NaturalAttack.AttackKind,
                DamageDice = monster.NaturalAttack.DamageDice,
                Av = monster.NaturalAttack.Av,
                Pv = monster.NaturalAttack.Pv,
                Mav = monster.NaturalAttack.Mav,
            },
        WeaponId = monster.WeaponId,
        ArmorId = monster.ArmorId,
        ShieldId = monster.ShieldId,
        OffHandId = monster.OffHandId,
        SkillIds = (monster.SkillIds ?? Array.Empty<string>()).ToArray(),
        DropTable = (monster.DropTable ?? Array.Empty<MonsterDropDefinition>())
            .Select(drop => drop is null
                ? throw new InvalidDataException($"Monster '{monster.Id}' has a null drop entry.")
                : new MonsterDropDefinition
                {
                    Type = drop.Type,
                    EquipmentId = drop.EquipmentId,
                    ConsumableId = drop.ConsumableId,
                    Chance = drop.Chance,
                    Quantity = drop.Quantity,
                    Unique = drop.Unique,
                })
            .ToArray(),
    };

    private static ExpeditionReport CreateReport(ExpeditionRuntimeState expedition) => new()
    {
        ExpeditionId = expedition.ExpeditionId,
        RequestId = expedition.Order.RequestId,
        PartyId = expedition.Order.PartyId,
        TargetRegionId = expedition.Order.TargetRegionId,
        TargetSpeciesId = expedition.Order.TargetSpeciesId,
        MonsterId = expedition.EncounterMonsterId,
        Outcome = expedition.BattleOutcome,
        DefeatedCount = expedition.DefeatedCount,
        BiomassReturned = expedition.BiomassReturned,
        Rounds = expedition.BattleRounds,
        Casualties = expedition.Casualties,
        DepartedDay = expedition.DepartedDay,
        ReturnedDay = expedition.ReturnedDay
            ?? throw new InvalidOperationException("A report cannot be created before return."),
        Route = expedition.Order.Route.ToArray(),
    };
}
