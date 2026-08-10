namespace IsekaiSim.Core.Sim;

public enum Season
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3,
}

/// <summary>
/// 世界時計。1年 = 4季 = 4ティック。
/// プレイヤーの入力とは無関係に進む。
/// </summary>
public sealed class WorldClock
{
    public int Year { get; private set; }
    public Season Season { get; private set; }

    /// <summary>世界開闢からの通算ティック数。</summary>
    public int TotalTicks { get; private set; }

    public WorldClock(int startYear = 1)
    {
        Year = startYear;
        Season = Season.Spring;
        TotalTicks = 0;
    }

    public void Advance()
    {
        TotalTicks++;
        if (Season == Season.Winter)
        {
            Season = Season.Spring;
            Year++;
        }
        else
        {
            Season = (Season)((int)Season + 1);
        }
    }

    public string Stamp() => $"{Year}年 {SeasonName(Season)}";

    public static string SeasonName(Season s) => s switch
    {
        Season.Spring => "春",
        Season.Summer => "夏",
        Season.Autumn => "秋",
        Season.Winter => "冬",
        _ => "?",
    };
}
