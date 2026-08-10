namespace IsekaiSim.Core.Sim;

public enum Season
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3,
}

/// <summary>セーブデータへ格納する世界時計の明示状態。</summary>
public sealed record WorldClockState(int StartYear, int Year, Season Season, int TotalTicks);

/// <summary>
/// 世界時計。1年 = 4季 = 4ティック。
/// プレイヤーの入力とは無関係に進む。
/// </summary>
public sealed class WorldClock
{
    public int StartYear { get; }
    public int Year { get; private set; }
    public Season Season { get; private set; }

    /// <summary>世界開闢からの通算ティック数。</summary>
    public int TotalTicks { get; private set; }

    public WorldClock(int startYear = 1)
    {
        if (startYear < 1) throw new ArgumentOutOfRangeException(nameof(startYear));
        StartYear = startYear;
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

    public WorldClockState CaptureState() => new(StartYear, Year, Season, TotalTicks);

    public void RestoreState(WorldClockState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.StartYear != StartYear)
            throw new ArgumentException("保存時計と現在の時計で開始年が一致していません。", nameof(state));
        if (state.Year < state.StartYear) throw new ArgumentOutOfRangeException(nameof(state), "年が開始年より前です。");
        if (!Enum.IsDefined(state.Season)) throw new ArgumentOutOfRangeException(nameof(state), "季節が不正です。");
        if (state.TotalTicks < 0) throw new ArgumentOutOfRangeException(nameof(state), "通算ティック数は0以上である必要があります。");

        int expectedYear = state.StartYear + state.TotalTicks / 4;
        Season expectedSeason = (Season)(state.TotalTicks % 4);
        if (state.Year != expectedYear || state.Season != expectedSeason)
        {
            throw new ArgumentException("年・季節・通算ティック数が一致していません。", nameof(state));
        }

        Year = state.Year;
        Season = state.Season;
        TotalTicks = state.TotalTicks;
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
