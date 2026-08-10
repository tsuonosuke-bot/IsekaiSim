using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Sim;

/// <summary>世界開闢時の生物配置。</summary>
public sealed class SeedEntry
{
    public required string RegionId { get; init; }
    public required string SpeciesId { get; init; }
    public required double Count { get; init; }
}

public static class WorldSeeder
{
    /// <summary>
    /// 初期個体群を置き、物質収支の基準値を記録する。
    /// 置いた生物のぶんだけ養分は減らない（開闢時の物質は世界に元からあったものとする）。
    /// </summary>
    public static void Seed(
        WorldState world,
        IEnumerable<SeedEntry> seeds,
        Action<string>? warn = null)
    {
        foreach (var seed in seeds)
        {
            var region = world.Map.Find(seed.RegionId);
            var species = world.FindSpecies(seed.SpeciesId);

            if (region is null || species is null) continue;
            if (!species.CanLiveIn(region.Terrain)) continue;

            var pop = region.Ensure(species);
            pop.Count += seed.Count;
            pop.Baseline = pop.Count;
        }

        // 食物網の一貫性チェック: 存在しない獲物を指している定義は事故のもと
        foreach (var species in world.Species.Values)
        {
            foreach (var diet in species.Diet)
            {
                if (!world.Species.ContainsKey(diet.PreySpeciesId))
                {
                    throw new InvalidOperationException(
                        $"種 '{species.Id}' の食性が未定義の種 '{diet.PreySpeciesId}' を指しています。");
                }
            }
        }

        VerifyViability(world);
        VerifySeedDensity(world);
        if (warn is not null)
        {
            ReportFoodlessHabitats(world, warn);
            ReportFragileBreakEven(world, warn);
        }

        world.InitialTotalMass = world.Map.TotalMass;
    }

    /// <summary>
    /// 「棲めるが、食べるものが何もない」地形を洗い出す。
    ///
    /// 食性の全項目がその地形に棲めない種は、そこへ置かれても流れ着いても必ず餓死する。
    /// 定義だけ見ても気付けないうえ、遠く離れた種が原因で落ちるので追いにくい。
    /// 別の地形では成立していることもあるので、止めずに知らせるだけにしてある。
    /// </summary>
    private static void ReportFoodlessHabitats(WorldState world, Action<string> warn)
    {
        var terrains = world.Map.Regions.Select(r => r.Terrain).Distinct().ToList();

        foreach (var species in world.Species.Values)
        {
            // 不朽は飢えない。食えなくてもただ朽ちるだけなので、ここでは問題にならない。
            if (species.Role != TrophicRole.Consumer || species.Diet.Count == 0) continue;

            foreach (var terrain in terrains)
            {
                if (!species.CanLiveIn(terrain)) continue;

                bool anyFood = species.Diet.Any(d =>
                    world.Species.TryGetValue(d.PreySpeciesId, out var prey) && prey.CanLiveIn(terrain));

                if (!anyFood)
                {
                    warn($"{species.Name} は{TerrainInfo.Name(terrain)}に棲めるが、" +
                         $"食性のどれもそこに棲めない。流れ着けば必ず餓死する。");
                }
            }
        }
    }

    /// <summary>
    /// 「増えも減りもしない満腹度」を求めて、それが高すぎる種を知らせる。
    ///
    /// 成立するかどうかの検査は満腹のときしか見ていないが、
    /// 生き物が実際に暮らすのは餌で頭打ちになった中途半端な満腹度のほうで、
    /// そこが損益分岐を下回っていれば、餌が足りていても静かに減り続ける。
    /// 硝子蝦がまさにこれで、分岐0.44に対し餌で決まる満腹度が0.43だった。
    /// </summary>
    private static void ReportFragileBreakEven(WorldState world, Action<string> warn)
    {
        foreach (var species in world.Species.Values)
        {
            if (species.Role != TrophicRole.Consumer) continue;

            int seasons = Math.Max(species.BreedingSeasons.Count, 1);
            double unitMass = species.UnitMass <= 0.0 ? 0.001 : species.UnitMass;

            double perSeasonCeiling = Math.Min(
                species.BirthRate,
                species.IntakePerCapita * species.AssimilationEfficiency / unitMass);

            double driveNeeded = species.BaseMortality * 4.0 / (perSeasonCeiling * seasons);
            double breakEven = species.SatiationThreshold +
                               driveNeeded * (Ecology.EcologyTick.FullSatiation - species.SatiationThreshold);

            if (breakEven >= 0.55)
            {
                warn($"{species.Name} は満腹度 {breakEven:0.00} を保ち続けないと減る。" +
                     $"餌が十分でもこの値を割れば落ちるので、捕食が乗るとほぼ戻らない。");
            }
        }
    }

    /// <summary>
    /// 初期配置が縄張りの上限を超えていないかを見る。
    ///
    /// 上限を超えて置くと繁殖が止まったまま捕食と老衰だけが進み、
    /// 上限まで落ちるあいだに獲物との釣り合いを崩して、そのまま消えることがある。
    /// 世界の開始時点から罠にかかっているのは、こちらの置き方が悪いだけなので弾く。
    /// </summary>
    private static void VerifySeedDensity(WorldState world)
    {
        foreach (var region in world.Map.Regions)
        {
            foreach (var pop in region.Populations.Values)
            {
                double perArea = pop.Species.MaxDensityPerArea;
                if (perArea <= 0.0) continue;

                double ceiling = region.Area * perArea;
                if (pop.Count <= ceiling) continue;

                throw new InvalidOperationException(
                    $"初期配置が縄張りの上限を超えています: {region.Name} の {pop.Species.Name} " +
                    $"{pop.Count:#,0} 体（上限 {ceiling:#,0} 体）。" +
                    $"seeds.json の数を減らすか、maxDensityPerArea を見直してください。");
            }
        }
    }

    /// <summary>
    /// 種として成立しうるかを検算する。
    ///
    /// 繁殖は同化した物質でしか購えないので、1季に作れる子の数には
    /// 「食える量 × 同化効率 ÷ 個体の重さ」という天井がある。
    /// これが死亡率に届かない種は、餌が無限にあっても必ず滅びる。
    /// 数値としては何も間違って見えないのに静かに死ぬので、ここで大声を上げる。
    /// </summary>
    private static void VerifyViability(WorldState world)
    {
        foreach (var species in world.Species.Values)
        {
            if (species.Role != TrophicRole.Consumer) continue;

            int breedingSeasons = Math.Max(species.BreedingSeasons.Count, 1);
            double unitMass = species.UnitMass <= 0.0 ? 0.001 : species.UnitMass;

            double perSeasonCeiling = Math.Min(
                species.BirthRate,
                species.IntakePerCapita * species.AssimilationEfficiency / unitMass);

            double annualBirths = perSeasonCeiling * breedingSeasons;
            double annualDeaths = species.BaseMortality * 4.0;

            if (annualBirths <= annualDeaths)
            {
                throw new InvalidOperationException(
                    $"種 '{species.Id}' ({species.Name}) は成立しません。" +
                    $"満腹でも年間出生は最大 {annualBirths:0.000} で、年間死亡 {annualDeaths:0.000} に届きません。" +
                    $"intakePerCapita・assimilationEfficiency を上げるか、unitMass・baseMortality を下げてください。");
            }
        }
    }
}
