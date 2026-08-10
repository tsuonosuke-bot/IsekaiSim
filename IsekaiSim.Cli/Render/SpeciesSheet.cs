using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;

namespace IsekaiSim.Cli.Render;

/// <summary>
/// 生き物の設計を1枚で見渡す表。
///
/// バランスを取る前に「この生き物は生き物として成立しているか」を確かめるための道具。
/// とくに損益分岐の満腹度が効く ——
/// これを下回ると餌が足りていても減り続けるので、
/// その種が実際に暮らす満腹度より高ければ、その時点で設計が破綻している。
/// </summary>
public static class SpeciesSheet
{
    public static void Print(WorldState world)
    {
        PrintProducers(world);
        PrintConsumers(world);
        PrintUndead(world);
        PrintDemons(world);
    }

    private static void PrintProducers(WorldState world)
    {
        WorldReport.Heading("植生");
        Console.WriteLine(
            "  " + Text.PadTo("種", 14) + Text.PadLeftTo("1体の重さ", 12) +
            Text.PadLeftTo("収容力/面積", 13) + Text.PadLeftTo("可食部", 8) +
            Text.PadLeftTo("成長", 7) + Text.PadLeftTo("枯死", 7) + "  生息地");

        foreach (var sp in world.Species.Values.Where(s => s.Role == TrophicRole.Producer))
        {
            Console.WriteLine(
                "  " + Text.PadTo(sp.Name, 14) +
                Text.PadLeftTo($"{sp.UnitMass:0.###}t", 12) +
                Text.PadLeftTo($"{sp.CarryingCapacityPerArea:#,0}", 13) +
                Text.PadLeftTo($"{sp.EdibleFraction:0.00}", 8) +
                Text.PadLeftTo($"{sp.GrowthRate:0.00}", 7) +
                Text.PadLeftTo($"{sp.BaseMortality:0.00}", 7) +
                "  " + Habitats(sp));
        }
    }

    private static void PrintConsumers(WorldState world)
    {
        WorldReport.Heading("生体");
        Console.WriteLine(
            "  " + Text.PadTo("種", 14) + Text.PadLeftTo("1体の重さ", 11) +
            Text.PadLeftTo("分岐満腹", 10) + Text.PadLeftTo("年出生", 9) +
            Text.PadLeftTo("年死亡", 9) + Text.PadLeftTo("縄張り", 9) + "  生息地");
        Console.WriteLine();

        foreach (var sp in world.Species.Values.Where(s => s.Role == TrophicRole.Consumer))
        {
            var (breakEven, births, deaths) = VitalMath(sp);

            string mark = breakEven >= 0.55 ? " ←危うい" : string.Empty;
            string territory = sp.MaxDensityPerArea > 0 ? $"{sp.MaxDensityPerArea:#,0}" : "—";

            Console.WriteLine(
                "  " + Text.PadTo(sp.Name, 14) +
                Text.PadLeftTo($"{sp.UnitMass:0.#####}t", 11) +
                Text.PadLeftTo($"{breakEven:0.00}", 10) +
                Text.PadLeftTo($"{births:0.00}", 9) +
                Text.PadLeftTo($"{deaths:0.00}", 9) +
                Text.PadLeftTo(territory, 9) +
                "  " + Habitats(sp) + mark);
        }

        Console.WriteLine();
        Console.WriteLine("  分岐満腹 = これを下回ると、餌が足りていても数が減り続ける満腹度。");
        Console.WriteLine("  年出生・年死亡 = 個体数に対する割合。満腹しきったときの上限と、飢えていないときの下限。");
    }

    private static void PrintUndead(WorldState world)
    {
        var undead = world.Species.Values.Where(s => s.Role == TrophicRole.Undead).ToList();
        if (undead.Count == 0) return;

        WorldReport.Heading("不朽 (繁殖せず、枯死した土地が起こす)");
        Console.WriteLine(
            "  " + Text.PadTo("種", 14) + Text.PadLeftTo("1体の重さ", 11) +
            Text.PadLeftTo("起動する枯死", 14) + Text.PadLeftTo("上限/面積", 11) +
            Text.PadLeftTo("朽ちる速さ", 12) + "  生息地");

        foreach (var sp in undead)
        {
            Console.WriteLine(
                "  " + Text.PadTo(sp.Name, 14) +
                Text.PadLeftTo($"{sp.UnitMass:0.###}t", 11) +
                Text.PadLeftTo($"{sp.AnimationBlightThreshold:0.00}", 14) +
                Text.PadLeftTo($"{sp.AnimationPerArea:#,0}", 11) +
                Text.PadLeftTo($"{sp.BaseMortality:0.000}", 12) +
                "  " + Habitats(sp));
        }
    }

    private static void PrintDemons(WorldState world)
    {
        var demons = world.Species.Values.Where(s => s.Role == TrophicRole.Demon).ToList();
        if (demons.Count == 0) return;

        WorldReport.Heading("デーモン (老いず、殖えず、冒険者にしか討たれない)");
        Console.WriteLine(
            "  " + Text.PadTo("種", 14) + Text.PadLeftTo("1体の重さ", 11) +
            Text.PadLeftTo("1季の食欲", 11) + Text.PadLeftTo("枯死/年/体", 11) +
            Text.PadLeftTo("上限/面積", 10) + "  生息地");

        foreach (var sp in demons)
        {
            Console.WriteLine(
                "  " + Text.PadTo(sp.Name, 14) +
                Text.PadLeftTo($"{sp.UnitMass:0.##}t", 11) +
                Text.PadLeftTo($"{sp.IntakePerCapita:0.##}t", 11) +
                Text.PadLeftTo($"{sp.BlightGenerationPerCapita:0.000}", 11) +
                Text.PadLeftTo(sp.MaxDensityPerArea > 0 ? $"{sp.MaxDensityPerArea:0}" : "—", 10) +
                "  " + Habitats(sp));
        }

        Console.WriteLine();
        Console.WriteLine("  枯死/年/体 = 1体がその土地に1年でどれだけ枯死を蒔くか。枯死ゼロの土地でも増える。");
    }

    /// <summary>損益分岐の満腹度と、年あたりの出生・死亡の上限／下限。</summary>
    private static (double BreakEven, double Births, double Deaths) VitalMath(SpeciesDefinition sp)
    {
        int seasons = Math.Max(sp.BreedingSeasons.Count, 1);
        double unitMass = sp.UnitMass <= 0.0 ? 0.001 : sp.UnitMass;

        double perSeason = Math.Min(sp.BirthRate, sp.IntakePerCapita * sp.AssimilationEfficiency / unitMass);
        double births = perSeason * seasons;
        double deaths = sp.BaseMortality * 4.0;

        double driveNeeded = births > 0 ? deaths / births : 99.0;
        double breakEven = sp.SatiationThreshold +
                           driveNeeded * (EcologyTick.FullSatiation - sp.SatiationThreshold);

        return (breakEven, births, deaths);
    }

    private static string Habitats(SpeciesDefinition sp)
    {
        string places = sp.Habitats.Count == 0
            ? "どこでも"
            : string.Join("・", sp.Habitats.Select(TerrainInfo.Name));

        return sp.Locomotion.HasFlag(Locomotion.Flight) ? places + " [飛]" : places;
    }
}
