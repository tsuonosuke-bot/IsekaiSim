namespace IsekaiSim.Core.World;

/// <summary>
/// 世界の高さ。地上・空・天の三層。
/// 層が違えば、隣り合っていても歩いては行けない。
/// </summary>
public enum WorldLayer
{
    /// <summary>地上。</summary>
    Surface,

    /// <summary>空。ミドルオーシャンのある高さ。</summary>
    Sky,

    /// <summary>天界。ミドルオーシャンのさらに上。</summary>
    Celestial,
}

/// <summary>地域と地域を繋ぐ道の種類。</summary>
public enum PassageKind
{
    /// <summary>陸続き。歩けるものなら誰でも越える。</summary>
    Land,

    /// <summary>空路。飛べるものしか越えない。</summary>
    Flight,

    /// <summary>登攀。天空の塔のような、登るしかない道。</summary>
    Ascent,
}

/// <summary>越え方。生き物が道を渡れるかはこれで決まる。</summary>
[Flags]
public enum Locomotion
{
    None = 0,

    /// <summary>歩く・這う・泳ぐ。陸続きの道を越えられる。</summary>
    Ground = 1,

    /// <summary>飛ぶ。空路を越えられる。</summary>
    Flight = 2,
}

/// <summary>隣接するひとつの地域への道。</summary>
public sealed class RegionLink
{
    public required string To { get; init; }

    public PassageKind Passage { get; init; } = PassageKind.Land;

    /// <summary>
    /// その道を、その越え方の生き物が渡れるか。
    ///
    /// 登攀は誰も渡れない。塔を登るのは道具と意志を持つものだけで、
    /// 生態系はそこを通らない ——「空の海の生きものが地上に降りてこない」理由がこれ。
    /// </summary>
    public bool CanBeCrossedBy(Locomotion locomotion) => Passage switch
    {
        PassageKind.Land => locomotion.HasFlag(Locomotion.Ground),
        PassageKind.Flight => locomotion.HasFlag(Locomotion.Flight),
        PassageKind.Ascent => false,
        _ => false,
    };
}

public static class PassageInfo
{
    public static string Name(PassageKind kind) => kind switch
    {
        PassageKind.Land => "陸路",
        PassageKind.Flight => "空路",
        PassageKind.Ascent => "登攀",
        _ => "?",
    };

    public static string Name(WorldLayer layer) => layer switch
    {
        WorldLayer.Surface => "地上",
        WorldLayer.Sky => "空",
        WorldLayer.Celestial => "天",
        _ => "?",
    };
}
