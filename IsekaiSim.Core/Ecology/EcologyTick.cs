using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Ecology;

/// <summary>
/// 生態系の1季ぶんの解決。このシミュレーターの心臓。
///
/// 1ティックの手順:
///   1. 気候を決める
///   2. 生産者が養分を生物量に変える  (養分 → 生物量)
///   3. 消費者が食う                   (生物量 → 生物量 + 養分)
///   4. 生死を適用する                 (生物量 → 養分)
///   5. 飢えたものが隣へ逃げる
///   6. 消えた個体群を絶滅として確定する
///
/// 物質は作られも消えもしない。増えるのは風化による養分流入だけ。
/// 「増やしたければ、どこかから持ってくるしかない」という一貫したルール。
/// </summary>
public static class EcologyTick
{
    /// <summary>捕食者が1季に奪える獲物生物量の上限（獲物の総生物量に対する割合）。</summary>
    private const double MaxPredationFraction = 0.85;

    /// <summary>この満腹度に達したら繁殖力を出し切る。1.0 は現実には到達しない。</summary>
    public const double FullSatiation = 0.75;

    /// <summary>
    /// 段階ごとの総物質量を覗くための穴。物質が湧いた／消えた場所を特定するのに使う。
    /// 何も刺さっていなければ完全に無視される。
    /// </summary>
    public static Action<string, double>? MassProbe;

    public static void Run(WorldState world)
    {
        foreach (var region in world.Map.Regions)
        {
            region.CurrentClimate = world.Climate.Evaluate(region.Climate, world.Clock.Season);
            foreach (var pop in region.Populations.Values) pop.ClearPending();
        }

        Probe(world, "開始");

        foreach (var region in world.Map.Regions) GrowProducers(region);
        Probe(world, "生産");

        foreach (var region in world.Map.Regions) ResolveFeeding(region, world.Clock.Season);
        Probe(world, "捕食");

        foreach (var region in world.Map.Regions) ApplyVitalRates(region);
        Probe(world, "生死");

        foreach (var region in world.Map.Regions) AnimateUndead(world, region);
        Probe(world, "起動");

        ResolveMigration(world);
        Probe(world, "移動");

        ResolveExtinctions(world);
        Probe(world, "絶滅");

        foreach (var region in world.Map.Regions)
        {
            double inflow = region.NutrientInflow * region.EffectiveFertility;
            region.Nutrients += inflow;
            world.CumulativeNutrientInflow += inflow;
            foreach (var pop in region.Populations.Values)
            {
                pop.CaptureFlows();
                pop.TicksEstablished++;
                pop.UpdateBaseline();
            }
        }
    }

    // ------------------------------------------------------------------
    // 2. 生産者
    // ------------------------------------------------------------------

    private static void GrowProducers(Region region)
    {
        foreach (var pop in region.Populations.Values)
        {
            var sp = pop.Species;
            if (sp.Role != TrophicRole.Producer) continue;
            if (pop.Count <= 0.0) continue;

            double suitability = Comfort(sp, region);
            pop.Satiation = suitability;

            // 耕地と野地は同じ土を奪い合う。作物は耕された分だけ、野生は残りだけ育つ。
            double landShare = sp.RequiresCultivation
                ? region.Cultivation
                : 1.0 - region.Cultivation;

            double capacity =
                region.Area * region.EffectiveFertility * sp.CarryingCapacityPerArea
                * suitability * landShare;

            // 生産者も個体でありうる（老樹人のように）。計算は生物量で、記録は個体数で行う。
            double unitMass = UnitMassOf(sp);
            double biomass = pop.Biomass;

            if (capacity <= 0.0001)
            {
                // 生きられない土地。生物量は養分へ崩れていく。
                double collapse = Math.Min(biomass * sp.GrowthRate, biomass);
                pop.Count -= collapse / unitMass;
                region.ReturnToNutrients(collapse);
            }
            else
            {
                double logistic = biomass * sp.GrowthRate * (1.0 - biomass / capacity);
                if (logistic > 0.0)
                {
                    // 成長には養分が要る。養分がなければ伸びない。
                    double actual = Math.Min(logistic, region.Nutrients);
                    pop.Count += actual / unitMass;
                    region.Nutrients -= actual;
                }
                else
                {
                    // 収容力を大きく超えているとき、式の上の枯死量は現存量を超えうる。
                    // ないものは枯れない。ここを閉じないと養分が湧く。
                    double dieback = Math.Min(-logistic, biomass);
                    pop.Count -= dieback / unitMass;
                    region.ReturnToNutrients(dieback);
                }
            }

            // 落葉・枯死による定常的な回転
            double turnover = pop.Biomass * sp.BaseMortality;
            pop.Count -= turnover / unitMass;
            region.ReturnToNutrients(turnover);

            if (pop.Count < 0.0) pop.Count = 0.0;
        }
    }

    // ------------------------------------------------------------------
    // 3. 捕食
    // ------------------------------------------------------------------

    private static void ResolveFeeding(Region region, Season season)
    {
        // 同じ獲物を複数の捕食者が狙う。奪い合いの上限をここで管理する。
        var claimed = new Dictionary<string, double>();

        foreach (var pop in region.Populations.Values)
        {
            var sp = pop.Species;
            if (sp.Role == TrophicRole.Producer) continue;
            if (pop.Count <= 0.0) { pop.Satiation = 0.0; continue; }

            double demand = pop.Count * sp.IntakePerCapita * SeasonalDemand(season);

            // 手の届く餌を数え上げる
            double supply = 0.0;
            var weights = new List<(PopulationState Prey, double Weight)>();
            foreach (var diet in sp.Diet)
            {
                var prey = region.Find(diet.PreySpeciesId);
                if (prey is null || prey.Count <= 0.0) continue;

                double alreadyTaken = claimed.GetValueOrDefault(prey.Species.Id);
                double reachable = prey.Biomass * prey.Species.EdibleFraction * MaxPredationFraction;
                double remaining = reachable - alreadyTaken;
                if (remaining <= 0.0) continue;

                double weight = remaining * diet.Preference;
                weights.Add((prey, weight));
                supply += weight;
            }

            bool undead = sp.Role == TrophicRole.Undead;
            bool demon = sp.Role == TrophicRole.Demon;

            if (supply <= 0.0)
            {
                if (undead)
                {
                    // 死者は飢えない。獲物がいなければ、ただ朽ちるのを待つだけ。
                    pop.Satiation = 1.0;
                    pop.PendingDeaths += pop.Count * DecayRate(sp, region);
                }
                else if (demon)
                {
                    // デーモンは飢えでは死なない。世界のルールがそこで途切れている。
                    pop.Satiation = 1.0;
                }
                else
                {
                    // 食うものが何もない。繁殖はせず、餓死だけが進む。
                    pop.Satiation = 0.0;
                    pop.PendingDeaths += pop.Count * (sp.BaseMortality + sp.StarvationMortality);
                }
                continue;
            }

            // Holling II 型。餌が薄いほど1個体あたりの獲得が伸び悩む。
            double perCapitaSupply = supply / Math.Max(pop.Count, 1.0);
            double satiation = perCapitaSupply / (perCapitaSupply + sp.HalfSaturation);

            double eaten = Math.Min(demand * satiation, supply);
            pop.Satiation = (undead || demon) ? 1.0 : satiation;

            // 獲物へ被害を割り振る
            foreach (var (prey, weight) in weights)
            {
                double share = weight / supply;
                double biomassTaken = eaten * share;
                double killed = biomassTaken / prey.Species.UnitMass;

                prey.PendingPredationLoss += killed;
                claimed[prey.Species.Id] = claimed.GetValueOrDefault(prey.Species.Id) + biomassTaken;
            }

            if (undead)
            {
                // 殺すが、身にはならない。奪った物質はそのまま土へ落ちる。
                // 不朽が増えるのは食ったからではなく、枯死した土地が起こすからである。
                region.ReturnToNutrients(eaten);
                pop.PendingDeaths += pop.Count * DecayRate(sp, region);
                continue;
            }

            if (demon)
            {
                // 殺すが、老いず、殖えず、朽ちない。奪った物質はそのまま土へ落ちる。
                // デーモンは生態系から何も受け取らず、何も返さない ——純粋な捕食圧として存在する。
                region.ReturnToNutrients(eaten);
                continue;
            }

            // 食った分のうち身にならなかった部分は、その場で養分へ戻る
            double assimilated = eaten * sp.AssimilationEfficiency;
            region.ReturnToNutrients(eaten - assimilated);

            // 繁殖は「同化した物質」で購う。物質のない繁殖は起こらない。
            double comfort = Comfort(sp, region);
            double effective = satiation * comfort;
            double births = 0.0;

            if (sp.BreedingSeasons.Contains(season) && effective >= sp.SatiationThreshold)
            {
                // 満腹度が FullSatiation に達したら満額産む。
                // 1.0 を基準にすると、気候の快適さが常に1未満である以上どの種も満額に届かない。
                double drive = Math.Min(
                    1.0,
                    (effective - sp.SatiationThreshold) / (FullSatiation - sp.SatiationThreshold));
                double desired = pop.Count * sp.BirthRate * drive;
                births = Math.Min(desired, assimilated / UnitMassOf(sp));
            }

            // 縄張りの上限。餌があっても、入る場所がなければ増えない。
            if (sp.MaxDensityPerArea > 0.0)
            {
                double ceiling = region.Area * sp.MaxDensityPerArea;
                births = Math.Clamp(births, 0.0, Math.Max(0.0, ceiling - pop.Count));
            }

            double spentOnBirths = births * UnitMassOf(sp);
            region.ReturnToNutrients(assimilated - spentOnBirths);

            pop.PendingBirths += births;

            double starvation = sp.StarvationMortality *
                                Math.Max(0.0, 1.0 - effective / sp.SatiationThreshold);
            pop.PendingDeaths += pop.Count * (sp.BaseMortality + starvation);
        }
    }

    // ------------------------------------------------------------------
    // 4. 生死の適用
    // ------------------------------------------------------------------

    private static void ApplyVitalRates(Region region)
    {
        foreach (var pop in region.Populations.Values)
        {
            var sp = pop.Species;

            // 捕食による損失を先に確定させる。この物質は既に捕食者が受け取っているので、
            // ここで養分へ返すと二重に湧く。順序が物質保存を守っている。
            double predation = Math.Min(pop.PendingPredationLoss, pop.Count);
            pop.Count -= predation;

            // 生産者は成長も枯死も GrowProducers で済んでいる
            if (sp.Role == TrophicRole.Producer) continue;

            // 食われ残った個体にだけ自然死と餓死がかかる
            double natural = Math.Min(pop.PendingDeaths, pop.Count);
            pop.Count -= natural;
            region.ReturnToNutrients(natural * sp.UnitMass);

            pop.Count += pop.PendingBirths;
            if (pop.Count < 0.0) pop.Count = 0.0;
        }
    }

    // ------------------------------------------------------------------
    // 4.5 不朽の起動
    // ------------------------------------------------------------------

    /// <summary>
    /// 枯死した土地が死骸を起こす。
    ///
    /// 不朽は繁殖しない。増えるのは土地が病んでいるからであって、
    /// 食ったからでも番ったからでもない。
    /// 動く体を組み上げる物質は養分プールから引かれるので、
    /// 死者が増えるほど土地は痩せ、緑が枯死を押し返せなくなる。
    /// </summary>
    private static void AnimateUndead(WorldState world, Region region)
    {
        if (region.BlightLevel <= 0.0) return;

        // 死霊術師のようなものが居れば、同じ土地からより多くが起き上がる
        double aura = 1.0;
        foreach (var pop in region.Populations.Values)
        {
            if (pop.Species.AnimationAura > 0.0 && pop.Count > 0.0)
            {
                aura += pop.Count * pop.Species.AnimationAura;
            }
        }
        aura = Math.Min(aura, 4.0);

        foreach (var species in world.Species.Values)
        {
            if (species.Role != TrophicRole.Undead) continue;
            if (species.AnimationPerArea <= 0.0) continue;
            if (!species.CanLiveIn(region.Terrain)) continue;
            if (region.BlightLevel < species.AnimationBlightThreshold) continue;

            double ceiling = region.Area * region.BlightLevel * species.AnimationPerArea * aura;

            var pop = region.Ensure(species);
            if (pop.Count >= ceiling) continue;

            double unitMass = UnitMassOf(species);
            double rise = (ceiling - pop.Count) * species.AnimationRate;

            // 土から取れる以上には起き上がれない
            double actual = Math.Min(rise * unitMass, region.Nutrients * 0.02);
            if (actual <= 0.0) continue;

            double populationBefore = pop.Count;
            double arrivingPopulation = actual / unitMass;
            bool wasAbsent = populationBefore < species.ExtinctionThreshold;

            pop.Count += arrivingPopulation;
            region.Nutrients -= actual;

            if (wasAbsent && pop.Count >= species.ExtinctionThreshold * 2.0 && species.Notable)
            {
                pop.TicksEstablished = 0;
                world.Chronicle.Record(
                    world.Clock,
                    Chronicle.EventKind.Arrival,
                    $"{region.Name}で{species.Name}が起き上がった。土が死者を返し始めている。",
                    Chronicle.EventCause.UndeadAnimation,
                    new Chronicle.RegionalSpeciesEventSubject(region.Id, species.Id),
                    new Chronicle.ArrivalMetrics(
                        Chronicle.ArrivalMechanism.UndeadAnimation,
                        arrivingPopulation,
                        pop.Count),
                    severity: 0.85);
            }
        }
    }

    /// <summary>不朽が朽ちる速さ。健やかな土地ほど早く崩れる。</summary>
    private static double DecayRate(SpeciesDefinition species, Region region) =>
        species.BaseMortality + species.StarvationMortality * (1.0 - region.BlightLevel);

    // ------------------------------------------------------------------
    // 5. 移動
    // ------------------------------------------------------------------

    private static void ResolveMigration(WorldState world)
    {
        var moves = new List<(Region To, SpeciesDefinition Species, double Count)>();

        foreach (var region in world.Map.Regions)
        {
            foreach (var pop in region.Populations.Values.ToList())
            {
                var sp = pop.Species;
                if (sp.Dispersal <= 0.0 || pop.Count <= 0.0) continue;

                double comfort = Comfort(sp, region);
                double effective = pop.Satiation * comfort;
                if (effective >= sp.SatiationThreshold) continue;

                double pressure = 1.0 - effective / sp.SatiationThreshold;
                double emigrants = pop.Count * sp.Dispersal * pressure;
                if (emigrants <= 0.0) continue;

                var destination = PickDestination(world, region, sp);
                if (destination is null) continue;

                pop.Count -= emigrants;
                pop.PendingEmigrants += emigrants;

                double arriving = emigrants * sp.MigrationSurvival;
                // 道中で死んだぶんの物質は行き先の土地へ落ちる
                destination.ReturnToNutrients((emigrants - arriving) * sp.UnitMass);
                moves.Add((destination, sp, arriving));
            }
        }

        foreach (var (to, species, count) in moves)
        {
            var pop = to.Ensure(species);
            bool wasEmpty = pop.Count <= 0.0;
            pop.Count += count;
            pop.PendingImmigrants += count;

            if (wasEmpty && pop.Count >= species.ExtinctionThreshold)
            {
                pop.TicksEstablished = 0;
                world.Chronicle.Record(
                    world.Clock,
                    Chronicle.EventKind.Arrival,
                    $"{to.Name}に{species.Name}が入り込んだ。",
                    Chronicle.EventCause.Migration,
                    new Chronicle.RegionalSpeciesEventSubject(to.Id, species.Id),
                    new Chronicle.ArrivalMetrics(
                        Chronicle.ArrivalMechanism.Migration,
                        count,
                        pop.Count),
                    severity: species.Notable ? 0.5 : 0.2);
            }
        }
    }

    /// <summary>逃げ込む先を選ぶ。餌があって気候がましな隣を選ぶだけの単純な判断。</summary>
    private static Region? PickDestination(WorldState world, Region from, SpeciesDefinition species)
    {
        Region? best = null;
        double bestScore = 0.0;

        foreach (var neighbor in world.Map.NeighborsOf(from, species.Locomotion))
        {
            if (!species.CanLiveIn(neighbor.Terrain)) continue;

            double comfort = Comfort(species, neighbor);
            if (comfort <= 0.01) continue;

            double food = 0.0;
            if (species.Role == TrophicRole.Producer)
            {
                food = neighbor.Nutrients;
            }
            else
            {
                foreach (var diet in species.Diet)
                {
                    var prey = neighbor.Find(diet.PreySpeciesId);
                    if (prey is not null) food += prey.Biomass * diet.Preference;
                }
            }

            double crowding = neighbor.CountOf(species.Id) * species.UnitMass;
            double score = comfort * (food / (food + crowding + 1.0));

            if (score > bestScore)
            {
                bestScore = score;
                best = neighbor;
            }
        }

        return best;
    }

    // ------------------------------------------------------------------
    // 6. 絶滅
    // ------------------------------------------------------------------

    private static void ResolveExtinctions(WorldState world)
    {
        // 世界がまだ組み上がっている最中は、誰も永久には失われない
        if (world.Clock.Year <= world.SettlingUntilYear) return;

        var globalCountsBefore = world.Species.Keys.ToDictionary(
            speciesId => speciesId,
            world.GlobalCountOf);
        var returnedBiomassBySpecies = new Dictionary<string, double>();

        foreach (var region in world.Map.Regions)
        {
            foreach (var pop in region.Populations.Values)
            {
                if (pop.Count <= 0.0 || pop.Count >= pop.Species.ExtinctionThreshold) continue;

                // 個体数が閾値を割った群れは、もう群れとして成立しない。
                double populationBefore = pop.Count;
                double biomassReturned = pop.Biomass;
                region.ReturnToNutrients(biomassReturned);
                returnedBiomassBySpecies[pop.Species.Id] =
                    returnedBiomassBySpecies.GetValueOrDefault(pop.Species.Id) + biomassReturned;
                pop.Count = 0.0;
                pop.Satiation = 0.0;

                // 根付いていた個体群だけを歴史に残す。
                // 一度消えた土地には隣から少数が流れ込んでは死ぬ、を繰り返す。
                // それを毎回書くと「消えた」が何度も並ぶので、腰を据えた群れだけを事件とみなす。
                bool wasEstablished =
                    pop.Baseline >= pop.Species.ExtinctionThreshold * 5.0 &&
                    pop.TicksEstablished >= 40;
                pop.Baseline = 0.0;
                pop.TicksEstablished = 0;

                if (pop.Species.Notable && wasEstablished)
                {
                    // 不朽は「死ぬ」のではなく朽ちる。血統が絶えたわけではない。
                    string text = pop.Species.Role == TrophicRole.Undead
                        ? $"{region.Name}の{pop.Species.Name}が朽ち果てた。土が静まっている。"
                        : $"{region.Name}から{pop.Species.Name}が消えた。";

                    world.Chronicle.Record(
                        world.Clock,
                        Chronicle.EventKind.LocalExtinction,
                        text,
                        pop.Species.Role == TrophicRole.Undead
                            ? Chronicle.EventCause.UndeadDecay
                            : Chronicle.EventCause.PopulationBelowViability,
                        new Chronicle.RegionalSpeciesEventSubject(region.Id, pop.Species.Id),
                        new Chronicle.ExtinctionMetrics(
                            populationBefore,
                            PopulationAfter: 0.0,
                            biomassReturned,
                            Permanent: false),
                        severity: 0.6);
                }
            }
        }

        foreach (var species in world.Species.Values)
        {
            // 不朽は血統ではない。全部朽ちても、土が病めばまた起き上がる。
            // ここを絶滅として数えると「絶滅は永久」という約束のほうが嘘になる。
            if (species.Role == TrophicRole.Undead) continue;

            if (world.IsGloballyExtinct(species.Id)) continue;
            if (world.GlobalCountOf(species.Id) > 0.0) continue;

            world.GloballyExtinct[species.Id] = world.Clock.Year;
            world.Chronicle.Record(
                world.Clock,
                Chronicle.EventKind.GlobalExtinction,
                $"{species.Name}が世界から絶えた。二度と戻らない。",
                Chronicle.EventCause.PopulationBelowViability,
                new Chronicle.SpeciesEventSubject(species.Id),
                new Chronicle.ExtinctionMetrics(
                    globalCountsBefore.GetValueOrDefault(species.Id),
                    PopulationAfter: 0.0,
                    returnedBiomassBySpecies.GetValueOrDefault(species.Id),
                    Permanent: true),
                severity: 1.0);
        }
    }

    // ------------------------------------------------------------------
    // 共通
    // ------------------------------------------------------------------

    private static void Probe(WorldState world, string phase)
    {
        MassProbe?.Invoke(phase, world.Map.TotalMass);
    }

    /// <summary>その種にとってその土地がどれだけ快適か (0.0〜1.0)。気候・地形・枯死の総合。</summary>
    public static double Comfort(SpeciesDefinition species, Region region)
    {
        if (!species.CanLiveIn(region.Terrain)) return 0.0;

        if (species.Role == TrophicRole.Undead)
        {
            // 死者に天気は関係ない。関係あるのは、その土地がどれだけ死んでいるかだけ。
            return Math.Clamp(0.15 + 0.85 * region.BlightLevel, 0.0, 1.0);
        }

        if (species.Role == TrophicRole.Demon)
        {
            // デーモンは気候にも枯死にも影響されない。世界の法則の外にいる。
            return 1.0;
        }

        double climate = species.ClimateSuitability(region.CurrentClimate);
        double blightPenalty = 1.0 - region.BlightLevel * (1.0 - species.BlightResistance);
        return Math.Clamp(climate * blightPenalty, 0.0, 1.0);
    }

    private static double SeasonalDemand(Season season) => season == Season.Winter ? 1.25 : 1.0;

    private static double UnitMassOf(SpeciesDefinition sp) =>
        sp.UnitMass <= 0.0 ? 0.001 : sp.UnitMass;
}
