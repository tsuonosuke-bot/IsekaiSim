using IsekaiSim.Game.Combat;

namespace IsekaiSim.Game.Campaign;

/// <summary>六枠編成と帰還後も残るHP・士気を持つパーティー状態。</summary>
public sealed record PartyState
{
    public const int FormationSize = 6;

    public required string PartyId { get; init; }
    public required string Name { get; init; }
    public required string HomeRegionId { get; init; }
    public required string CurrentRegionId { get; init; }
    public required CombatantState?[] Members { get; init; }
    public required MoraleState Morale { get; init; }
    public string? ActiveExpeditionId { get; init; }

    public static PartyState Create(
        string partyId,
        string name,
        string homeRegionId,
        CombatantState?[] members,
        MoraleState? morale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partyId);
        if (partyId.Contains(':'))
            throw new ArgumentException("A party ID cannot contain ':'.", nameof(partyId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeRegionId);
        ArgumentNullException.ThrowIfNull(members);
        if (members.Length != FormationSize)
        {
            throw new ArgumentException(
                $"A party formation must contain exactly {FormationSize} slots.",
                nameof(members));
        }

        CombatantState[] present = members.OfType<CombatantState>().ToArray();
        if (present.Length == 0)
            throw new ArgumentException("A party must contain at least one combatant.", nameof(members));
        if (present.Select(member => member.CombatantId).Distinct(StringComparer.Ordinal).Count() != present.Length)
            throw new ArgumentException("Combatant IDs in a party must be unique.", nameof(members));

        int moraleMax = present.Sum(member => member.Profile.MaxMorale);
        return new PartyState
        {
            PartyId = partyId,
            Name = name,
            HomeRegionId = homeRegionId,
            CurrentRegionId = homeRegionId,
            Members = members.ToArray(),
            Morale = morale ?? new MoraleState(Math.Max(1, moraleMax)),
        };
    }
}
