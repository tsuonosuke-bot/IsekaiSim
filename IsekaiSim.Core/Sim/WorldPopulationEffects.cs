using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Sim;

/// <summary>
/// 世界の外因によって地域個体群から失われた量と、地域へ戻った物質の内訳。
/// 原因となった主体は持たず、世界に実際に起きた変化だけを表す。
/// </summary>
public sealed record ExternalMortalityResult(
    string RegionId,
    string SpeciesId,
    double RequestedCount,
    double PopulationBefore,
    double RemovedCount,
    double PopulationAfter,
    double BiomassReturned);

/// <summary>
/// 生態系の季節処理以外から個体群へ作用する、中立な世界操作。
/// 冒険者やギルドなど、外因を発生させた主体については一切関知しない。
/// </summary>
public static class WorldPopulationEffects
{
    /// <summary>
    /// 指定した地域個体群から個体を減らし、その全生物量を地域の養分へ戻す。
    /// 要求数が現存数を超える場合は現存数だけを除く。
    /// </summary>
    public static ExternalMortalityResult ApplyExternalMortality(
        WorldState world,
        string regionId,
        string speciesId,
        double requestedCount)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(regionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(speciesId);
        if (!double.IsFinite(requestedCount) || requestedCount < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedCount),
                requestedCount,
                "外因死亡の要求数は有限の0以上である必要があります。");
        }

        Region region = world.Map.Find(regionId)
            ?? throw new ArgumentException($"地域 '{regionId}' は世界に存在しません。", nameof(regionId));
        SpeciesDefinition species = world.FindSpecies(speciesId)
            ?? throw new ArgumentException($"種 '{speciesId}' は世界に存在しません。", nameof(speciesId));
        PopulationState population = region.Find(speciesId)
            ?? throw new ArgumentException(
                $"地域 '{regionId}' に種 '{speciesId}' の個体群は存在しません。",
                nameof(speciesId));

        if (!ReferenceEquals(population.Species, species) &&
            !string.Equals(population.Species.Id, species.Id, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"地域 '{regionId}' の個体群 '{speciesId}' が世界の種定義と一致しません。");
        }

        double populationBefore = population.Count;
        // Region.TotalBiomass と同じ定義を使うことで、定義オブジェクトが再構築されていても
        // 減った生物量と戻す養分を必ず一致させる。
        double unitMass = population.Species.UnitMass;
        if (!IsFiniteNonNegative(populationBefore) ||
            !IsFiniteNonNegative(unitMass) ||
            !IsFiniteNonNegative(region.Nutrients))
        {
            throw new InvalidDataException(
                $"地域 '{regionId}' の種 '{speciesId}' または養分に不正な値があります。");
        }

        double removedCount = Math.Min(requestedCount, populationBefore);
        double populationAfter = populationBefore - removedCount;
        double biomassReturned = removedCount * unitMass;
        double nutrientsAfter = region.Nutrients + biomassReturned;
        if (!IsFiniteNonNegative(populationAfter) ||
            !IsFiniteNonNegative(biomassReturned) ||
            !IsFiniteNonNegative(nutrientsAfter))
        {
            throw new InvalidDataException("外因死亡の計算結果が表現可能な範囲を超えました。");
        }

        // すべての検証を終えてから同時に反映し、失敗時に世界を部分更新しない。
        population.Count = populationAfter;
        region.Nutrients = nutrientsAfter;

        return new ExternalMortalityResult(
            region.Id,
            species.Id,
            requestedCount,
            populationBefore,
            removedCount,
            populationAfter,
            biomassReturned);
    }

    private static bool IsFiniteNonNegative(double value) =>
        double.IsFinite(value) && value >= 0.0;
}
