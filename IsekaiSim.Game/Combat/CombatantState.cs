using System.Text.Json.Serialization;

namespace IsekaiSim.Game.Combat;

public sealed record CombatantRuntimeState(string CombatantId, int MaxHp, int CurrentHp);

/// <summary>戦闘をまたいで保持できる、個体ごとの可変HP状態。</summary>
public sealed record CombatantState
{
    public string CombatantId { get; init; }
    public CombatProfile Profile { get; init; }
    public int MaxHp { get; init; }
    public int CurrentHp { get; set; }

    [JsonIgnore]
    public bool IsAlive => CurrentHp > 0;

    [JsonConstructor]
    public CombatantState(string combatantId, CombatProfile profile, int maxHp, int currentHp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(combatantId);
        ArgumentNullException.ThrowIfNull(profile);
        if (maxHp <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxHp), maxHp, "Maximum HP must be positive.");
        if (currentHp is < 0 || currentHp > maxHp)
            throw new ArgumentOutOfRangeException(nameof(currentHp), currentHp, "Current HP must be between zero and maximum HP.");

        CombatantId = combatantId;
        Profile = profile;
        MaxHp = maxHp;
        CurrentHp = currentHp;
    }

    public static CombatantState Create(string combatantId, CombatProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new CombatantState(combatantId, profile, profile.MaxHp, profile.MaxHp);
    }

    public CombatantRuntimeState CaptureState() => new(CombatantId, MaxHp, CurrentHp);

    public void RestoreState(CombatantRuntimeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!string.Equals(state.CombatantId, CombatantId, StringComparison.Ordinal))
            throw new ArgumentException("Combatant ID does not match this combatant.", nameof(state));
        if (state.MaxHp != MaxHp)
            throw new ArgumentException("Maximum HP does not match this combatant.", nameof(state));
        if (state.CurrentHp is < 0 || state.CurrentHp > MaxHp)
            throw new ArgumentOutOfRangeException(nameof(state), "Current HP must be between zero and maximum HP.");

        CurrentHp = state.CurrentHp;
    }
}
