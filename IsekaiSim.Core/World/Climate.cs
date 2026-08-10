using IsekaiSim.Core.Sim;

namespace IsekaiSim.Core.World;

/// <summary>地域固有の気候の素質。ここは変化しない土地の性格。</summary>
public sealed class ClimateProfile
{
    /// <summary>年平均気温 (℃)。</summary>
    public double BaseTemperature { get; init; }

    /// <summary>季節による気温振幅 (℃)。夏と冬の差の半分。</summary>
    public double TemperatureAmplitude { get; init; } = 10.0;

    /// <summary>年平均降水量の指標 (0.0〜2.0、1.0 が標準)。</summary>
    public double BaseRainfall { get; init; } = 1.0;

    /// <summary>雨季がどの季節に寄っているか。</summary>
    public Season WetSeason { get; init; } = Season.Summer;
}

/// <summary>ある時点の、ある地域の実際の気候。</summary>
public readonly struct ClimateState
{
    public double Temperature { get; init; }
    public double Rainfall { get; init; }

    public ClimateState(double temperature, double rainfall)
    {
        Temperature = temperature;
        Rainfall = rainfall;
    }
}

/// <summary>進行中の異常気象を保存するための状態。</summary>
public sealed record ClimateAnomalyState(
    string Name,
    double TemperatureShift,
    double RainfallShift,
    int RemainingYears);

/// <summary>気候システムの保存可能な状態。</summary>
public sealed record ClimateSystemState(
    double LongCyclePhase,
    double LongCycleSpeed,
    double GlobalTemperatureShift,
    double GlobalRainfallShift,
    ClimateAnomalyState? ActiveAnomaly);

/// <summary>
/// 世界規模の気候変動。数十年スケールのうねりと、突発的な異常気象を持つ。
/// これが年代記に「時代」を生む主要因のひとつ。
/// </summary>
public sealed class ClimateSystem
{
    private readonly GameRandom _rng;

    /// <summary>長周期のうねり（小氷期・温暖期）。</summary>
    private double _longCyclePhase;
    private double _longCycleSpeed;

    /// <summary>現在進行中の異常気象。</summary>
    public ClimateAnomaly? ActiveAnomaly { get; private set; }

    public double GlobalTemperatureShift { get; private set; }
    public double GlobalRainfallShift { get; private set; }

    public ClimateSystem(GameRandom rng)
    {
        _rng = rng;
        _longCyclePhase = rng.Range(0.0, Math.PI * 2);
        // 60〜140年周期
        _longCycleSpeed = (Math.PI * 2) / rng.Range(60.0, 140.0);
    }

    /// <summary>1年ぶん進める（年初に呼ぶ）。</summary>
    public ClimateAnomaly? AdvanceYear()
    {
        _longCyclePhase += _longCycleSpeed;

        double cycleTemp = Math.Sin(_longCyclePhase) * 2.2;
        double cycleRain = Math.Cos(_longCyclePhase * 0.7) * 0.18;

        ClimateAnomaly? started = null;

        if (ActiveAnomaly is { } active)
        {
            active.RemainingYears--;
            if (active.RemainingYears <= 0)
            {
                ActiveAnomaly = null;
            }
        }
        else if (_rng.Chance(0.05))
        {
            started = RollAnomaly();
            ActiveAnomaly = started;
        }

        GlobalTemperatureShift = cycleTemp + (ActiveAnomaly?.TemperatureShift ?? 0.0);
        GlobalRainfallShift = cycleRain + (ActiveAnomaly?.RainfallShift ?? 0.0);

        return started;
    }

    public ClimateSystemState CaptureState() => new(
        _longCyclePhase,
        _longCycleSpeed,
        GlobalTemperatureShift,
        GlobalRainfallShift,
        ActiveAnomaly is null
            ? null
            : new ClimateAnomalyState(
                ActiveAnomaly.Name,
                ActiveAnomaly.TemperatureShift,
                ActiveAnomaly.RainfallShift,
                ActiveAnomaly.RemainingYears));

    public void RestoreState(ClimateSystemState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!double.IsFinite(state.LongCyclePhase) ||
            !double.IsFinite(state.LongCycleSpeed) || state.LongCycleSpeed <= 0.0 ||
            !double.IsFinite(state.GlobalTemperatureShift) ||
            !double.IsFinite(state.GlobalRainfallShift))
        {
            throw new ArgumentException("気候状態に不正な数値があります。", nameof(state));
        }

        _longCyclePhase = state.LongCyclePhase;
        _longCycleSpeed = state.LongCycleSpeed;
        GlobalTemperatureShift = state.GlobalTemperatureShift;
        GlobalRainfallShift = state.GlobalRainfallShift;
        ActiveAnomaly = state.ActiveAnomaly is null
            ? null
            : new ClimateAnomaly(
                state.ActiveAnomaly.Name,
                state.ActiveAnomaly.TemperatureShift,
                state.ActiveAnomaly.RainfallShift,
                state.ActiveAnomaly.RemainingYears);
    }

    private ClimateAnomaly RollAnomaly()
    {
        int kind = _rng.Range(0, 4);
        return kind switch
        {
            0 => new ClimateAnomaly("大旱魃", 0.0, -0.40, _rng.Range(2, 6)),
            1 => new ClimateAnomaly("長雨の年", 0.0, +0.35, _rng.Range(2, 5)),
            2 => new ClimateAnomaly("冷夏", -3.0, -0.10, _rng.Range(2, 7)),
            _ => new ClimateAnomaly("灼熱の季", +3.2, -0.20, _rng.Range(2, 5)),
        };
    }

    /// <summary>地域と季節から実際の気候を求める。</summary>
    public ClimateState Evaluate(ClimateProfile profile, Season season)
    {
        // 春0 夏1 秋2 冬3 → 春と秋が平年並み、夏が最高、冬が最低
        double seasonAngle = ((int)season / 4.0) * Math.PI * 2.0;
        double seasonalTemp = Math.Sin(seasonAngle) * profile.TemperatureAmplitude;

        double temperature = profile.BaseTemperature + seasonalTemp + GlobalTemperatureShift;

        double wetBonus = season == profile.WetSeason ? 0.45 : -0.12;
        double rainfall = Math.Max(0.0, profile.BaseRainfall + wetBonus + GlobalRainfallShift);

        return new ClimateState(temperature, rainfall);
    }
}

public sealed class ClimateAnomaly
{
    public string Name { get; }
    public double TemperatureShift { get; }
    public double RainfallShift { get; }
    public int RemainingYears { get; set; }

    public ClimateAnomaly(string name, double temperatureShift, double rainfallShift, int years)
    {
        Name = name;
        TemperatureShift = temperatureShift;
        RainfallShift = rainfallShift;
        RemainingYears = years;
    }
}
