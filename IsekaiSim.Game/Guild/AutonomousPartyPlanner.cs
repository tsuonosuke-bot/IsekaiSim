using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Combat;
using IsekaiSim.Game.Content;

namespace IsekaiSim.Game.Guild;

/// <summary>
/// 冒険者自身の装備特性から初期隊列を決める。依頼者向けAPIには隊列入力を公開しない。
/// </summary>
public static class AutonomousPartyPlanner
{
    public static PartyState CreateParty(
        string partyId,
        string partyName,
        string homeRegionId,
        IEnumerable<AdventurerDefinition> adventurers,
        MoraleState? morale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(partyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeRegionId);
        ArgumentNullException.ThrowIfNull(adventurers);

        AdventurerDefinition[] roster = adventurers.ToArray();
        if (roster.Length is < 1 or > PartyState.FormationSize)
            throw new ArgumentException("パーティー人数は1～6人である必要があります。", nameof(adventurers));
        if (roster.Any(member => member is null) ||
            roster.Select(member => member.Id).Distinct(StringComparer.Ordinal).Count() != roster.Length)
        {
            throw new ArgumentException("冒険者IDは空でなく、パーティー内で一意である必要があります。", nameof(adventurers));
        }

        var formation = new CombatantState?[PartyState.FormationSize];
        foreach (AdventurerDefinition adventurer in roster
                     .OrderBy(member => member.Weapon.IsRanged)
                     .ThenBy(member => member.Id, StringComparer.Ordinal))
        {
            CombatProfile profile = CombatProfileFactory.Create(adventurer);
            int slot = adventurer.Weapon.IsRanged
                ? FindEmptySlot(formation, 3, PartyState.FormationSize)
                : FindEmptySlot(formation, 0, 3);
            if (slot < 0)
            {
                slot = adventurer.Weapon.IsRanged
                    ? FindEmptySlot(formation, 0, 3)
                    : FindEmptySlot(formation, 3, PartyState.FormationSize);
            }

            if (slot < 0)
                throw new InvalidOperationException("自律隊列に空きがありません。");
            formation[slot] = CombatantState.Create($"{partyId}:{adventurer.Id}", profile);
        }

        return PartyState.Create(partyId, partyName, homeRegionId, formation, morale);
    }

    private static int FindEmptySlot(CombatantState?[] formation, int start, int endExclusive)
    {
        for (int slot = start; slot < endExclusive; slot++)
        {
            if (formation[slot] is null)
                return slot;
        }
        return -1;
    }
}
