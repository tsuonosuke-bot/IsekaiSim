using IsekaiSim.Core.Sim;

namespace IsekaiSim.Game.Combat;

/// <summary>AIRPG の命中・貫通・損傷を、外部から注入した乱数だけで解決する純粋な規則群。</summary>
public static class QudCombatRules
{
    public const int MinThreat = 1;
    public const int MaxThreat = 7;
    public const int ModifierBaseline = 8;
    public const int ModifierStep = 2;

    public const int HitDie = 20;
    public const int BaseDv = 6;
    public const int CriticalRoll = 20;
    public const int FumbleRoll = 1;

    public const int PenetrationDie = 10;
    public const int PenetrationOffset = -2;
    public const int PenetrationRollsPerSet = 3;
    public const int PenetrationPvDecay = 2;
    public const int CriticalPvBonus = 1;
    public const int MaxPenetrations = 20;

    public const int DefaultWeaponPv = 4;
    public const int UnlimitedStatBonus = 99;
    public static readonly Dice DefaultDamageDice = new(1, 2);

    public readonly record struct HitResult(
        int Roll,
        int Total,
        bool Hit,
        bool Critical);

    public readonly record struct AttackResult(
        int Pv,
        int Av,
        int Penetrations,
        int Damage);

    public static int Modifier(int stat) =>
        (int)Math.Floor((stat - ModifierBaseline) / (double)ModifierStep);

    public static int ClampThreat(int threat) => Math.Clamp(threat, MinThreat, MaxThreat);

    public static HitResult RollToHit(GameRandom random, int toHitBonus, int dv)
    {
        ArgumentNullException.ThrowIfNull(random);

        int roll = random.Range(1, HitDie + 1);
        bool critical = roll == CriticalRoll;
        bool fumble = roll == FumbleRoll;
        int total = checked(roll + toHitBonus);
        bool hit = critical || (!fumble && total > dv);
        return new HitResult(roll, total, hit, critical);
    }

    /// <summary>1d10-2。最大目が出るたび同じダイスを振り足す。</summary>
    public static int RollPenetrationDie(GameRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);

        int total = 0;
        int die;
        do
        {
            die = random.Range(1, PenetrationDie + 1);
            total = checked(total + die + PenetrationOffset);
        }
        while (die == PenetrationDie);

        return total;
    }

    public static int RollPenetrations(GameRandom random, int pv, int av)
    {
        ArgumentNullException.ThrowIfNull(random);

        int penetrations = 0;
        int currentPv = pv;
        while (penetrations < MaxPenetrations)
        {
            int successes = 0;
            for (int i = 0; i < PenetrationRollsPerSet; i++)
            {
                if (RollPenetrationDie(random) + currentPv > av)
                    successes++;
            }

            if (successes == 0)
                break;

            penetrations++;
            if (successes < PenetrationRollsPerSet)
                break;

            currentPv = checked(currentPv - PenetrationPvDecay);
        }

        return penetrations;
    }

    public static AttackResult ResolveAttack(
        GameRandom random,
        int pv,
        int av,
        Dice damageDice,
        bool critical)
    {
        ArgumentNullException.ThrowIfNull(random);

        int resolvedPv = critical ? checked(pv + CriticalPvBonus) : pv;
        int resolvedAv = Math.Max(0, av);
        int penetrations = RollPenetrations(random, resolvedPv, resolvedAv);
        if (critical && penetrations == 0)
            penetrations = 1;

        int damage = 0;
        for (int i = 0; i < penetrations; i++)
            damage = checked(damage + damageDice.Roll(random));

        return new AttackResult(resolvedPv, resolvedAv, penetrations, Math.Max(0, damage));
    }

    public static int EffectivePv(
        int weaponBasePv,
        int statModifier,
        int maxStatBonus,
        int flatBonus)
    {
        int cappedStatBonus = Math.Min(statModifier, maxStatBonus);
        return checked(weaponBasePv + cappedStatBonus + flatBonus);
    }
}
