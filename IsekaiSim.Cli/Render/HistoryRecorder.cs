using IsekaiSim.Core.Sim;

namespace IsekaiSim.Cli.Render;

/// <summary>毎年の世界の姿を控えておく。あとから歴史の形を眺めるため。</summary>
public sealed class HistoryRecorder
{
    private readonly Dictionary<string, List<double>> _speciesCounts = new();
    private readonly Dictionary<string, List<double>> _regionBlight = new();
    private readonly List<double> _totalBiomass = new();
    private readonly List<double> _blightRatio = new();

    public IReadOnlyList<double> TotalBiomass => _totalBiomass;
    public IReadOnlyList<double> BlightRatio => _blightRatio;

    public IReadOnlyList<double> CountsOf(string speciesId) =>
        _speciesCounts.TryGetValue(speciesId, out var list) ? list : Array.Empty<double>();

    public IReadOnlyList<double> BlightOf(string regionId) =>
        _regionBlight.TryGetValue(regionId, out var list) ? list : Array.Empty<double>();

    public void Capture(WorldState world)
    {
        foreach (var species in world.Species.Values)
        {
            if (!_speciesCounts.TryGetValue(species.Id, out var list))
            {
                list = new List<double>();
                _speciesCounts[species.Id] = list;
            }
            list.Add(world.GlobalCountOf(species.Id));
        }

        foreach (var region in world.Map.Regions)
        {
            if (!_regionBlight.TryGetValue(region.Id, out var list))
            {
                list = new List<double>();
                _regionBlight[region.Id] = list;
            }
            list.Add(region.BlightLevel);
        }

        _totalBiomass.Add(world.Map.Regions.Sum(r => r.TotalBiomass));
        _blightRatio.Add(world.BlightRatio);
    }
}
