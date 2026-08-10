using System.Text.Json.Serialization;

namespace IsekaiSim.Game.Combat;

public sealed record MoraleRuntimeState(int Max, int Current);

/// <summary>パーティ全体の保存可能な士気状態。</summary>
public sealed record MoraleState
{
    public const float HpLossDrainMultiplier = 1.3f;
    public const int AllyDownDrain = 40;
    public const int ThreatGapDrainPerRank = 20;
    public const int ThreatGapDrainCap = 60;
    public const float VictoryRecoverRate = 0.2f;
    public const float RestRecoverRate = 0.5f;

    public int Max { get; init; }
    public int Current { get; set; }

    [JsonIgnore]
    public bool IsBroken => Current <= 0;

    [JsonConstructor]
    public MoraleState(int max, int current)
    {
        if (max <= 0)
            throw new ArgumentOutOfRangeException(nameof(max), max, "Maximum morale must be positive.");
        if (current is < 0 || current > max)
            throw new ArgumentOutOfRangeException(nameof(current), current, "Current morale must be between zero and maximum morale.");

        Max = max;
        Current = current;
    }

    public MoraleState(int max) : this(max, max)
    {
    }

    public int Drain(int amount)
    {
        if (amount <= 0)
            return 0;
        int before = Current;
        Current = Math.Max(0, Current - amount);
        return before - Current;
    }

    public int DrainFromDamage(int damage, int partyMaxHp)
    {
        if (damage <= 0 || partyMaxHp <= 0)
            return 0;
        int amount = (int)Math.Round(Max * ((float)damage / partyMaxHp) * HpLossDrainMultiplier);
        return Drain(amount);
    }

    public int DrainForAlliesDown(int count) => Drain(AllyDownDrain * Math.Max(0, count));

    public int DrainForThreatGap(int gap) => gap <= 0
        ? 0
        : Drain(Math.Min(ThreatGapDrainCap, gap * ThreatGapDrainPerRank));

    public int Restore(int amount)
    {
        if (amount <= 0)
            return 0;
        int before = Current;
        Current = Math.Min(Max, Current + amount);
        return Current - before;
    }

    public int RestoreRate(float rate) => rate <= 0
        ? 0
        : Restore((int)Math.Ceiling(Max * rate));

    public MoraleRuntimeState CaptureState() => new(Max, Current);

    public void RestoreState(MoraleRuntimeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Max != Max)
            throw new ArgumentException("Maximum morale does not match this morale state.", nameof(state));
        if (state.Current is < 0 || state.Current > Max)
            throw new ArgumentOutOfRangeException(nameof(state), "Current morale must be between zero and maximum morale.");

        Current = state.Current;
    }
}
