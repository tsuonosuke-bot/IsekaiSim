namespace IsekaiSim.Core.Sim;

/// <summary>
/// 決定論的な乱数源。同じシードなら同じ歴史が再生される。
/// 「世界は勝手に回っているが、法則は一貫している」ための土台。
/// </summary>
public sealed class GameRandom
{
    private readonly Random _random;

    public int Seed { get; }

    public GameRandom(int seed)
    {
        Seed = seed;
        _random = new Random(seed);
    }

    /// <summary>0.0 以上 1.0 未満。</summary>
    public double NextDouble() => _random.NextDouble();

    /// <summary>min 以上 max 未満。</summary>
    public double Range(double min, double max) => min + (max - min) * _random.NextDouble();

    /// <summary>min 以上 maxExclusive 未満の整数。</summary>
    public int Range(int min, int maxExclusive) => _random.Next(min, maxExclusive);

    /// <summary>確率 p で true。</summary>
    public bool Chance(double p) => _random.NextDouble() < p;

    /// <summary>平均 0・標準偏差 1 の正規乱数 (Box-Muller)。</summary>
    public double NextGaussian()
    {
        double u1 = 1.0 - _random.NextDouble();
        double u2 = 1.0 - _random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    /// <summary>1.0 を中心に ±spread 程度で揺らぐ係数。生物の「ばらつき」用。</summary>
    public double Jitter(double spread) => Math.Max(0.0, 1.0 + NextGaussian() * spread);

    public T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];
}
