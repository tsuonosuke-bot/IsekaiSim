using System.Text;
using IsekaiSim.Cli.Data;
using IsekaiSim.Cli.Render;
using IsekaiSim.Core.Sim;

Console.OutputEncoding = Encoding.UTF8;

int years = ArgInt(args, "--years", 200);
int seed = ArgInt(args, "--seed", 20260809);
double minSeverity = ArgDouble(args, "--severity", 0.6);
bool showState = !args.Contains("--no-state");

string dataDirectory = Path.Combine(AppContext.BaseDirectory, "Data");

WorldState world;
try
{
    var warnings = new List<string>();
    world = MasterLoader.BuildWorld(dataDirectory, seed, warnings.Add);
    foreach (var w in warnings) Console.WriteLine($"  ⚠ {w}");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"世界を組み立てられませんでした: {ex.Message}");
    return 1;
}

if (args.Contains("--guild") || args.Contains("--prototype"))
{
    return RequestBoardDemo.Run(
        world,
        dataDirectory,
        automatic: args.Contains("--auto"));
}

if (args.Contains("--expedition"))
{
    ExpeditionDemo.Run(world, dataDirectory);
    return 0;
}

Console.WriteLine();
Console.WriteLine("  異世界シミュレーター — 世界ティック検証");
Console.WriteLine($"  seed={seed}  期間={years}年  (プレイヤーは存在しない)");

WorldReport.PrintGeography(world);
WorldReport.PrintFoodWeb(world);

if (args.Contains("--species"))
{
    SpeciesSheet.Print(world);
    Console.WriteLine();
    return 0;
}

int traceAt = Array.IndexOf(args, "--trace");
if (traceAt >= 0 && traceAt + 2 < args.Length)
{
    PopulationTrace.Run(world, args[traceAt + 1], args[traceAt + 2], years);
    Console.WriteLine();
    return 0;
}

if (args.Contains("--audit"))
{
    MassAudit.Run(world);
    Console.WriteLine();
    return 0;
}

var simulation = new Simulation(world);
var history = new HistoryRecorder();

history.Capture(world);
for (int i = 0; i < years; i++)
{
    simulation.AdvanceYear();
    history.Capture(world);
}

WorldReport.PrintChronicle(world, minSeverity);
WorldReport.PrintTrajectories(world, history, years);

if (showState) WorldReport.PrintRegionState(world);

WorldReport.PrintMassBalance(world);

Console.WriteLine();
return 0;

static int ArgInt(string[] args, string name, int fallback)
{
    int index = Array.IndexOf(args, name);
    if (index < 0 || index + 1 >= args.Length) return fallback;
    return int.TryParse(args[index + 1], out int value) ? value : fallback;
}

static double ArgDouble(string[] args, string name, double fallback)
{
    int index = Array.IndexOf(args, name);
    if (index < 0 || index + 1 >= args.Length) return fallback;
    return double.TryParse(args[index + 1], out double value) ? value : fallback;
}
