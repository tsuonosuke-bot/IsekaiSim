namespace IsekaiSim.Core.World;

public enum TerrainType
{
    Grassland,
    Forest,
    Wetland,
    Mountain,
    Canyon,
    Coast,
    Ruins,
    Blightland,

    /// <summary>空に浮かぶ海。地上とは繋がっておらず、飛べるものしか行けない。</summary>
    SkyOcean,

    /// <summary>天空の塔。層をまたぐ唯一の陸の道。</summary>
    Tower,

    /// <summary>天界。ミドルオーシャンのさらに上。</summary>
    Heavens,
}

public static class TerrainInfo
{
    public static string Name(TerrainType t) => t switch
    {
        TerrainType.Grassland => "草原",
        TerrainType.Forest => "森林",
        TerrainType.Wetland => "湿地",
        TerrainType.Mountain => "山岳",
        TerrainType.Canyon => "渓谷",
        TerrainType.Coast => "海岸",
        TerrainType.Ruins => "遺跡",
        TerrainType.Blightland => "枯死圏",
        TerrainType.SkyOcean => "天海",
        TerrainType.Tower => "塔",
        TerrainType.Heavens => "天界",
        _ => "不明",
    };
}
