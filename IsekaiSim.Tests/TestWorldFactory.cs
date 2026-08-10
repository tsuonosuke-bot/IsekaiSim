using System.Security.Cryptography;
using System.Text;
using IsekaiSim.Cli.Data;
using IsekaiSim.Core.Sim;

namespace IsekaiSim.Tests;

internal static class TestWorldFactory
{
    internal static string DataDirectory => Path.Combine(AppContext.BaseDirectory, "Data");

    public static Simulation CreateSimulation(int seed)
    {
        var warnings = new List<string>();
        var world = MasterLoader.BuildWorld(DataDirectory, seed, warnings.Add);
        Assert.Empty(warnings);
        return new Simulation(world);
    }

    public static string Fingerprint(Simulation simulation)
    {
        string json = SimulationSaveSerializer.Serialize(simulation);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}
