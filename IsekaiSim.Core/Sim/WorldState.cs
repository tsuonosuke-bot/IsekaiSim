using IsekaiSim.Core.Chronicle;
using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Sim;

/// <summary>
/// 世界そのもの。
///
/// 設計上の約束:
///   この型はプレイヤーの存在を一切知らない。ギルドも冒険者も参照しない。
///   世界はプレイヤーがいなくても回り、プレイヤーはあとから「観測者」として接続される。
/// </summary>
public sealed class WorldState
{
    public required WorldMap Map { get; init; }
    public required IReadOnlyDictionary<string, SpeciesDefinition> Species { get; init; }
    public required WorldClock Clock { get; init; }
    public required RandomStreams RandomStreams { get; init; }

    /// <summary>
    /// この世界を組み立てたマスターデータ一式のSHA-256。
    /// セーブ再開時に、同じIDでも内容が変わったマスターを拒否するために使う。
    /// </summary>
    public required string ContentFingerprint { get; init; }

    /// <summary>
    /// 生態系専用の乱数源。互換性のため残しているが、新しいシステムは
    /// <see cref="RandomStreams"/> から用途別ストリームを取得する。
    /// </summary>
    public GameRandom Rng => RandomStreams.Ecology;
    public required ClimateSystem Climate { get; init; }
    public required Chronicle.Chronicle Chronicle { get; init; }

    /// <summary>世界から永久に失われた種。復活しない。</summary>
    public Dictionary<string, int> GloballyExtinct { get; } = new();

    /// <summary>
    /// この年までは、個体数がどれだけ落ちても種を消さない。
    /// 手で置いた初期配置が釣り合いへ落ち着くまでの揺れで種が消えると、
    /// 以後の世界がこちらの初期値の下手さを引きずってしまう。
    /// </summary>
    public int SettlingUntilYear { get; set; }

    /// <summary>物質保存の検算用に記録する開闢時の総物質量。</summary>
    public double InitialTotalMass { get; set; }

    /// <summary>風化によって世界に流入した養分の累計。物質保存の検算に使う唯一の外部入力。</summary>
    public double CumulativeNutrientInflow { get; set; }

    public SpeciesDefinition? FindSpecies(string id) =>
        Species.TryGetValue(id, out var s) ? s : null;

    public double GlobalCountOf(string speciesId) =>
        Map.Regions.Sum(r => r.CountOf(speciesId));

    public bool IsGloballyExtinct(string speciesId) => GloballyExtinct.ContainsKey(speciesId);

    /// <summary>枯死圏に飲まれた地域の割合。世界の余命の指標。</summary>
    public double BlightRatio =>
        Map.Regions.Count == 0 ? 0.0 : Map.Regions.Average(r => r.BlightLevel);
}
