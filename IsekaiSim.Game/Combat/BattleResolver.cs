using IsekaiSim.Core.Sim;

namespace IsekaiSim.Game.Combat;

/// <summary>AIRPG式の最小戦闘を、注入された保存可能乱数だけで最後まで解決する。</summary>
public static class BattleResolver
{
    public const int MaxSideSize = 6;
    public const int FrontSlotCount = 3;
    public const double FrontTargetChance = 0.8;
    public const int RearCoverDvBonus = 2;
    public const int RearMeleeToHitPenalty = 3;
    public const int SurvivalPartyHpPercent = 50;
    public const int SurvivalMemberHpPercent = 25;
    public const int MaxActions = 300;

    /// <summary>
    /// Request 内の CombatantState.CurrentHp と MoraleState.Current を戦闘後状態へ更新する。
    /// 戦闘は1回の呼び出しで完結し、途中状態を外部には残さない。
    /// </summary>
    public static BattleResult Resolve(BattleRequest request, GameRandom random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        Validate(request);

        var events = new List<CombatEvent>
        {
            new BattleStartedEvent(
                CountAlive(request.Adventurers),
                CountAlive(request.Enemies),
                request.Morale.Current,
                request.Morale.Max),
        };

        int actions = 0;
        int round = 0;
        int partyMaxHp = request.Adventurers
            .Where(member => member is not null)
            .Sum(member => member!.MaxHp);

        int threatGap = AverageThreat(request.Enemies) - AverageThreat(request.Adventurers);
        int threatDrain = request.Morale.DrainForThreatGap(threatGap);
        if (threatDrain > 0)
        {
            events.Add(new MoraleChangedEvent(
                round,
                actions,
                MoraleChangeCause.ThreatGap,
                -threatDrain,
                request.Morale.Current,
                request.Morale.Max));
        }

        while (actions < MaxActions)
        {
            round++;
            events.Add(new RoundStartedEvent(round, actions));

            int partyHpAtRoundStart = SumCurrentHp(request.Adventurers);
            int partyDowned = 0;
            var queue = BuildActionQueue(request, random);

            foreach (ActionEntry entry in queue)
            {
                if (actions >= MaxActions)
                    break;

                CombatantState actor = entry.Combatant;
                if (!actor.IsAlive)
                    continue;

                CombatantState?[] opponents = entry.Side == CombatSide.Adventurers
                    ? request.Enemies
                    : request.Adventurers;
                if (!AnyAlive(opponents))
                    break;

                CombatantState target = PickTarget(opponents, random);
                int targetSlot = SlotOf(opponents, target);

                int toHit = actor.Profile.ToHit;
                if (entry.Slot >= FrontSlotCount && !actor.Profile.IsRanged)
                    toHit -= RearMeleeToHitPenalty;

                int targetDv = target.Profile.Dv;
                if (targetSlot >= FrontSlotCount && HasAliveFront(opponents))
                    targetDv += RearCoverDvBonus;

                int targetAv = actor.Profile.AttackKind == AttackKind.Magic
                    ? Math.Max(0, target.Profile.Mav)
                    : Math.Max(0, target.Profile.Av);
                int basePv = actor.Profile.EffectivePv;
                int hpBefore = target.CurrentHp;

                QudCombatRules.HitResult hit = QudCombatRules.RollToHit(random, toHit, targetDv);
                int resolvedPv = basePv;
                int penetrations = 0;
                int damage = 0;
                if (hit.Hit)
                {
                    QudCombatRules.AttackResult attack = QudCombatRules.ResolveAttack(
                        random,
                        basePv,
                        targetAv,
                        actor.Profile.DamageDice,
                        hit.Critical);
                    resolvedPv = attack.Pv;
                    penetrations = attack.Penetrations;
                    damage = attack.Damage;
                    target.CurrentHp = Math.Max(0, target.CurrentHp - damage);
                }

                actions++;
                events.Add(new AttackResolvedEvent(
                    round,
                    actions,
                    actor.CombatantId,
                    target.CombatantId,
                    entry.Side,
                    actor.Profile.AttackKind,
                    hit.Roll,
                    hit.Total,
                    targetDv,
                    hit.Hit,
                    hit.Critical,
                    resolvedPv,
                    targetAv,
                    penetrations,
                    damage,
                    hpBefore,
                    target.CurrentHp));

                if (hpBefore > 0 && !target.IsAlive)
                {
                    CombatSide targetSide = Opposite(entry.Side);
                    events.Add(new CombatantDownedEvent(
                        round,
                        actions,
                        target.CombatantId,
                        targetSide));
                    if (targetSide == CombatSide.Adventurers)
                        partyDowned++;
                }

                if (!AnyAlive(request.Enemies))
                {
                    return Finish(
                        request,
                        BattleOutcome.AdventurersWon,
                        RetreatReason.None,
                        round,
                        actions,
                        events);
                }

                if (!AnyAlive(request.Adventurers))
                {
                    return Finish(
                        request,
                        BattleOutcome.EnemiesWon,
                        RetreatReason.None,
                        round,
                        actions,
                        events);
                }
            }

            int netHpLoss = partyHpAtRoundStart - SumCurrentHp(request.Adventurers);
            int damageDrain = request.Morale.DrainFromDamage(netHpLoss, partyMaxHp);
            if (damageDrain > 0)
            {
                events.Add(new MoraleChangedEvent(
                    round,
                    actions,
                    MoraleChangeCause.Damage,
                    -damageDrain,
                    request.Morale.Current,
                    request.Morale.Max));
            }

            int downDrain = request.Morale.DrainForAlliesDown(partyDowned);
            if (downDrain > 0)
            {
                events.Add(new MoraleChangedEvent(
                    round,
                    actions,
                    MoraleChangeCause.AllyDown,
                    -downDrain,
                    request.Morale.Current,
                    request.Morale.Max));
            }

            if (request.Morale.IsBroken)
            {
                return Finish(
                    request,
                    BattleOutcome.AdventurersRetreated,
                    RetreatReason.MoraleBroken,
                    round,
                    actions,
                    events);
            }

            if (request.Policy == ExpeditionPolicy.SurvivalFirst
                && ShouldSurvivalFirstRetreat(request.Adventurers))
            {
                return Finish(
                    request,
                    BattleOutcome.AdventurersRetreated,
                    RetreatReason.SurvivalPolicy,
                    round,
                    actions,
                    events);
            }
        }

        return Finish(
            request,
            BattleOutcome.AdventurersRetreated,
            RetreatReason.BattleStalemate,
            round,
            actions,
            events);
    }

    public static bool ShouldSurvivalFirstRetreat(IEnumerable<CombatantState?> party)
    {
        ArgumentNullException.ThrowIfNull(party);

        CombatantState[] alive = party
            .Where(member => member is { IsAlive: true })
            .Select(member => member!)
            .ToArray();
        if (alive.Length == 0)
            return false;

        int maxHp = alive.Sum(member => member.MaxHp);
        int currentHp = alive.Sum(member => member.CurrentHp);
        bool partyInDanger = currentHp * 100 <= maxHp * SurvivalPartyHpPercent;
        bool memberInDanger = alive.Any(member =>
            member.CurrentHp * 100 <= member.MaxHp * SurvivalMemberHpPercent);
        return partyInDanger || memberInDanger;
    }

    private static List<ActionEntry> BuildActionQueue(BattleRequest request, GameRandom random)
    {
        IEnumerable<ActionEntry> adventurers = request.Adventurers
            .Select((member, slot) => new { member, slot })
            .Where(entry => entry.member is { IsAlive: true })
            .Select(entry => new ActionEntry(entry.member!, CombatSide.Adventurers, entry.slot));
        IEnumerable<ActionEntry> enemies = request.Enemies
            .Select((member, slot) => new { member, slot })
            .Where(entry => entry.member is { IsAlive: true })
            .Select(entry => new ActionEntry(entry.member!, CombatSide.Enemies, entry.slot));

        return adventurers
            .Concat(enemies)
            .OrderByDescending(entry => entry.Combatant.Profile.ToHit)
            .ThenBy(_ => random.NextDouble())
            .ToList();
    }

    private static CombatantState PickTarget(CombatantState?[] side, GameRandom random)
    {
        var front = new List<CombatantState>();
        var rear = new List<CombatantState>();
        for (int slot = 0; slot < side.Length; slot++)
        {
            CombatantState? member = side[slot];
            if (member is not { IsAlive: true })
                continue;
            (slot < FrontSlotCount ? front : rear).Add(member);
        }

        bool pickFront = front.Count > 0
            && (rear.Count == 0 || random.NextDouble() < FrontTargetChance);
        List<CombatantState> pool = pickFront ? front : rear;
        if (pool.Count == 0)
            pool = pickFront ? rear : front;
        if (pool.Count == 0)
            throw new InvalidOperationException("Cannot choose a target from a defeated side.");

        return PickWeightedBySquishiness(pool, random);
    }

    private static CombatantState PickWeightedBySquishiness(
        IReadOnlyList<CombatantState> pool,
        GameRandom random)
    {
        var weights = new double[pool.Count];
        double sum = 0.0;
        for (int index = 0; index < pool.Count; index++)
        {
            CombatProfile profile = pool[index].Profile;
            int toughness = Math.Max(0, profile.Av) +
                            Math.Max(0, profile.Mav) +
                            Math.Max(0, profile.Dv);
            double weight = 1.0 / (1.0 + toughness / 10.0);
            weights[index] = weight;
            sum += weight;
        }

        if (sum <= 0.0)
            return pool[random.Range(0, pool.Count)];

        double roll = random.NextDouble() * sum;
        double cumulative = 0.0;
        for (int index = 0; index < pool.Count; index++)
        {
            cumulative += weights[index];
            if (roll <= cumulative)
                return pool[index];
        }
        return pool[^1];
    }

    private static BattleResult Finish(
        BattleRequest request,
        BattleOutcome outcome,
        RetreatReason retreatReason,
        int rounds,
        int actions,
        List<CombatEvent> events)
    {
        events.Add(new BattleEndedEvent(rounds, actions, outcome, retreatReason));
        return new BattleResult(
            request.BattleId,
            outcome,
            retreatReason,
            rounds,
            actions,
            request.Morale.Current,
            request.Morale.Max,
            Snapshots(request),
            events.ToArray());
    }

    private static CombatantSnapshot[] Snapshots(BattleRequest request)
    {
        IEnumerable<CombatantSnapshot> adventurers = request.Adventurers
            .Select((member, slot) => Snapshot(member, CombatSide.Adventurers, slot))
            .Where(snapshot => snapshot is not null)
            .Select(snapshot => snapshot!);
        IEnumerable<CombatantSnapshot> enemies = request.Enemies
            .Select((member, slot) => Snapshot(member, CombatSide.Enemies, slot))
            .Where(snapshot => snapshot is not null)
            .Select(snapshot => snapshot!);
        return adventurers.Concat(enemies).ToArray();
    }

    private static CombatantSnapshot? Snapshot(
        CombatantState? member,
        CombatSide side,
        int slot) => member is null
        ? null
        : new CombatantSnapshot(
            member.CombatantId,
            member.Profile.Id,
            side,
            slot,
            member.MaxHp,
            member.CurrentHp,
            member.IsAlive);

    private static int CountAlive(CombatantState?[] side) =>
        side.Count(member => member is { IsAlive: true });

    private static bool AnyAlive(CombatantState?[] side) =>
        side.Any(member => member is { IsAlive: true });

    private static int SumCurrentHp(CombatantState?[] side) =>
        side.Where(member => member is { IsAlive: true }).Sum(member => member!.CurrentHp);

    private static int AverageThreat(CombatantState?[] side)
    {
        int[] threats = side
            .Where(member => member is { IsAlive: true })
            .Select(member => QudCombatRules.ClampThreat(member!.Profile.Threat))
            .ToArray();
        return threats.Length == 0
            ? 1
            : (int)Math.Round(threats.Average());
    }

    private static int SlotOf(CombatantState?[] side, CombatantState target)
    {
        for (int slot = 0; slot < side.Length; slot++)
        {
            if (ReferenceEquals(side[slot], target))
                return slot;
        }
        throw new InvalidOperationException("Target is not present in its combat side.");
    }

    private static bool HasAliveFront(CombatantState?[] side)
    {
        for (int slot = 0; slot < Math.Min(FrontSlotCount, side.Length); slot++)
        {
            if (side[slot] is { IsAlive: true })
                return true;
        }
        return false;
    }

    private static CombatSide Opposite(CombatSide side) => side == CombatSide.Adventurers
        ? CombatSide.Enemies
        : CombatSide.Adventurers;

    private static void Validate(BattleRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BattleId);
        ArgumentNullException.ThrowIfNull(request.Adventurers);
        ArgumentNullException.ThrowIfNull(request.Enemies);
        ArgumentNullException.ThrowIfNull(request.Morale);

        if (request.Adventurers.Length > MaxSideSize)
            throw new ArgumentException($"Adventurer side cannot exceed {MaxSideSize} slots.", nameof(request));
        if (request.Enemies.Length > MaxSideSize)
            throw new ArgumentException($"Enemy side cannot exceed {MaxSideSize} slots.", nameof(request));
        if (!Enum.IsDefined(request.Policy))
            throw new ArgumentOutOfRangeException(nameof(request), "Expedition policy is not supported.");
        if (!AnyAlive(request.Adventurers))
            throw new ArgumentException("Adventurer side must contain at least one living combatant.", nameof(request));
        if (!AnyAlive(request.Enemies))
            throw new ArgumentException("Enemy side must contain at least one living combatant.", nameof(request));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (CombatantState member in request.Adventurers
                     .Concat(request.Enemies)
                     .Where(member => member is not null)
                     .Select(member => member!))
        {
            if (!ids.Add(member.CombatantId))
                throw new ArgumentException($"Combatant ID '{member.CombatantId}' is duplicated.", nameof(request));
            ValidateProfile(member.Profile);
        }
    }

    private static void ValidateProfile(CombatProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Id);
        if (profile.MaxStatBonus < 0)
            throw new ArgumentOutOfRangeException(nameof(profile), "MaxStatBonus cannot be negative.");
        if (!Enum.IsDefined(profile.AttackKind))
            throw new ArgumentOutOfRangeException(nameof(profile), "Attack kind is not supported.");
    }

    private sealed record ActionEntry(
        CombatantState Combatant,
        CombatSide Side,
        int Slot);
}
