namespace IsekaiSim.Core.World;

/// <summary>地域の集合と隣接関係。</summary>
public sealed class WorldMap
{
    private readonly Dictionary<string, Region> _regions;
    private readonly List<Region> _ordered;

    public WorldMap(IEnumerable<Region> regions)
    {
        _ordered = regions.ToList();
        _regions = _ordered.ToDictionary(r => r.Id, r => r);
    }

    public IReadOnlyList<Region> Regions => _ordered;

    public Region this[string id] => _regions[id];

    public Region? Find(string id) => _regions.TryGetValue(id, out var r) ? r : null;

    /// <summary>指定の越え方で渡れる隣だけを返す。省略すると陸続きの隣。</summary>
    public IEnumerable<Region> NeighborsOf(Region region, Locomotion locomotion = Locomotion.Ground)
    {
        foreach (var link in region.Links)
        {
            if (!link.CanBeCrossedBy(locomotion)) continue;
            if (_regions.TryGetValue(link.To, out var n)) yield return n;
        }
    }

    /// <summary>道の種類を問わず、繋がっている隣をすべて返す。地誌の表示用。</summary>
    public IEnumerable<(Region Region, PassageKind Passage)> LinksOf(Region region)
    {
        foreach (var link in region.Links)
        {
            if (_regions.TryGetValue(link.To, out var n)) yield return (n, link.Passage);
        }
    }

    /// <summary>世界全体の総物質量。物質保存の検算用。</summary>
    public double TotalMass => _ordered.Sum(r => r.TotalMass);
}
