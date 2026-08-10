namespace IsekaiSim.Core.Sim;

/// <summary>
/// キャンペーン内の暦日。
/// 現実の暦には依存せず、1年は4季、1季は13週、1週は7日で構成される。
/// </summary>
public readonly record struct CampaignDate
{
    public int Year { get; }
    public Season Season { get; }

    /// <summary>現在の季節内の週（1～13）。</summary>
    public int WeekOfSeason { get; }

    /// <summary>現在の週内の日（1～7）。</summary>
    public int DayOfWeek { get; }

    /// <summary>現在の年内の週（1～52）。</summary>
    public int WeekOfYear => (int)Season * CampaignClock.WeeksPerSeason + WeekOfSeason;

    public CampaignDate(int year, Season season, int weekOfSeason, int dayOfWeek)
    {
        if (year < 1)
            throw new ArgumentOutOfRangeException(nameof(year), year, "年は1以上である必要があります。");
        if (!Enum.IsDefined(season))
            throw new ArgumentOutOfRangeException(nameof(season), season, "季節が定義されていません。");
        if (weekOfSeason is < 1 or > CampaignClock.WeeksPerSeason)
            throw new ArgumentOutOfRangeException(
                nameof(weekOfSeason),
                weekOfSeason,
                $"季節内の週は1～{CampaignClock.WeeksPerSeason}である必要があります。");
        if (dayOfWeek is < 1 or > CampaignClock.DaysPerWeek)
            throw new ArgumentOutOfRangeException(
                nameof(dayOfWeek),
                dayOfWeek,
                $"週内の日は1～{CampaignClock.DaysPerWeek}である必要があります。");

        Year = year;
        Season = season;
        WeekOfSeason = weekOfSeason;
        DayOfWeek = dayOfWeek;
    }

    public override string ToString() =>
        $"{Year}年 {WorldClock.SeasonName(Season)} {WeekOfSeason}週 {DayOfWeek}日";
}

/// <summary>
/// <see cref="CampaignClock"/> を保存・復元するための最小状態。
/// 現在日時はこの2値から一意に復元される。
/// </summary>
public sealed record CampaignClockState
{
    public int StartYear { get; init; }
    public long ElapsedDays { get; init; }

    public CampaignClockState(int startYear, long elapsedDays)
    {
        CampaignClock.ValidateState(startYear, elapsedDays);
        StartYear = startYear;
        ElapsedDays = elapsedDays;
    }
}

/// <summary>季節境界をまたいだときの通知内容。</summary>
public sealed class SeasonBoundaryCrossedEventArgs : EventArgs
{
    /// <summary>境界直前の日（前の季節の13週7日）。</summary>
    public CampaignDate PreviousDate { get; }

    /// <summary>境界直後の日（新しい季節の1週1日）。</summary>
    public CampaignDate CurrentDate { get; }

    /// <summary>キャンペーン開始から境界までの通算日数。</summary>
    public long ElapsedDays { get; }

    public SeasonBoundaryCrossedEventArgs(
        CampaignDate previousDate,
        CampaignDate currentDate,
        long elapsedDays)
    {
        if (elapsedDays < CampaignClock.DaysPerSeason)
            throw new ArgumentOutOfRangeException(nameof(elapsedDays), elapsedDays, "季節境界の日数ではありません。");
        if (elapsedDays % CampaignClock.DaysPerSeason != 0)
            throw new ArgumentException("日数は季節境界と一致する必要があります。", nameof(elapsedDays));

        PreviousDate = previousDate;
        CurrentDate = currentDate;
        ElapsedDays = elapsedDays;
    }
}

/// <summary>
/// 旅・加工などの日／週進行を扱う決定論的なキャンペーン時計。
/// 13週ごとに季節境界を通知するが、世界シミュレーション自体には依存しない。
/// </summary>
public sealed class CampaignClock
{
    public const int DaysPerWeek = 7;
    public const int WeeksPerSeason = 13;
    public const int SeasonsPerYear = 4;
    public const int DaysPerSeason = DaysPerWeek * WeeksPerSeason;
    public const int WeeksPerYear = WeeksPerSeason * SeasonsPerYear;
    public const int DaysPerYear = DaysPerSeason * SeasonsPerYear;

    private bool _isAdvancing;

    public int StartYear { get; private set; }
    public long ElapsedDays { get; private set; }
    public long ElapsedWeeks => ElapsedDays / DaysPerWeek;
    public CampaignDate CurrentDate => DateAt(ElapsedDays);
    public int Year => CurrentDate.Year;
    public Season Season => CurrentDate.Season;
    public int WeekOfSeason => CurrentDate.WeekOfSeason;
    public int WeekOfYear => CurrentDate.WeekOfYear;
    public int DayOfWeek => CurrentDate.DayOfWeek;

    /// <summary>
    /// 季節境界ごとに同期的に発生する。複数季を一度に進めた場合も古い境界から順に通知する。
    /// </summary>
    public event EventHandler<SeasonBoundaryCrossedEventArgs>? SeasonBoundaryCrossed;

    public CampaignClock(int startYear = 1)
    {
        ValidateState(startYear, 0);
        StartYear = startYear;
    }

    public CampaignClock(CampaignClockState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state.StartYear, state.ElapsedDays);
        StartYear = state.StartYear;
        ElapsedDays = state.ElapsedDays;
    }

    public CampaignClockState CaptureState() => new(StartYear, ElapsedDays);

    /// <summary>
    /// 時計を保存状態へ戻す。復元そのものでは季節境界イベントを発生させない。
    /// </summary>
    public void RestoreState(CampaignClockState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_isAdvancing)
            throw new InvalidOperationException("日時の進行中に状態を復元することはできません。");

        ValidateState(state.StartYear, state.ElapsedDays);
        StartYear = state.StartYear;
        ElapsedDays = state.ElapsedDays;
    }

    public void AdvanceWeeks(long weeks)
    {
        if (weeks < 0)
            throw new ArgumentOutOfRangeException(nameof(weeks), weeks, "進める週数は0以上である必要があります。");

        long days;
        try
        {
            days = checked(weeks * DaysPerWeek);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(weeks), weeks, "週数が大きすぎます。");
        }

        AdvanceDays(days);
    }

    public void AdvanceDays(long days)
    {
        if (days < 0)
            throw new ArgumentOutOfRangeException(nameof(days), days, "進める日数は0以上である必要があります。");
        if (_isAdvancing)
            throw new InvalidOperationException("季節境界の通知中に時計を進めることはできません。");

        long targetElapsedDays;
        try
        {
            targetElapsedDays = checked(ElapsedDays + days);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(days), days, "通算日数が大きすぎます。");
        }

        // イベント発生前に、最終日時まで表現できることを確認する。
        ValidateState(StartYear, targetElapsedDays);
        if (days == 0)
            return;

        _isAdvancing = true;
        try
        {
            long nextBoundary = checked((ElapsedDays / DaysPerSeason + 1) * DaysPerSeason);
            while (nextBoundary <= targetElapsedDays)
            {
                ElapsedDays = nextBoundary;
                SeasonBoundaryCrossed?.Invoke(
                    this,
                    new SeasonBoundaryCrossedEventArgs(
                        DateAt(nextBoundary - 1),
                        DateAt(nextBoundary),
                        nextBoundary));

                nextBoundary = checked(nextBoundary + DaysPerSeason);
            }

            ElapsedDays = targetElapsedDays;
        }
        finally
        {
            _isAdvancing = false;
        }
    }

    internal static void ValidateState(int startYear, long elapsedDays)
    {
        if (startYear < 1)
            throw new ArgumentOutOfRangeException(nameof(startYear), startYear, "開始年は1以上である必要があります。");
        if (elapsedDays < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedDays), elapsedDays, "通算日数は0以上である必要があります。");

        long yearOffset = elapsedDays / DaysPerYear;
        if (yearOffset > int.MaxValue - (long)startYear)
            throw new ArgumentOutOfRangeException(nameof(elapsedDays), elapsedDays, "年が表現可能な範囲を超えます。");
    }

    private CampaignDate DateAt(long elapsedDays)
    {
        long yearOffset = elapsedDays / DaysPerYear;
        int dayOfYear = (int)(elapsedDays % DaysPerYear);
        var season = (Season)(dayOfYear / DaysPerSeason);
        int dayOfSeason = dayOfYear % DaysPerSeason;

        return new CampaignDate(
            checked(StartYear + (int)yearOffset),
            season,
            dayOfSeason / DaysPerWeek + 1,
            dayOfSeason % DaysPerWeek + 1);
    }
}
