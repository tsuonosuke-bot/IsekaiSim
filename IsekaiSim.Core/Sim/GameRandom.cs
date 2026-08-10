namespace IsekaiSim.Core.Sim;

/// <summary>
/// <see cref="GameRandom"/> の保存可能な状態。
/// </summary>
/// <remarks>
/// <paramref name="State"/> は次の乱数を生成する直前の SplitMix64 状態を表す。
/// </remarks>
public readonly record struct GameRandomState(
    int Seed,
    ulong State,
    string Algorithm = GameRandom.Algorithm);

/// <summary>
/// 決定論的で保存可能な乱数源。同じシードまたは同じ状態なら、同じ乱数列が再生される。
/// 「世界は勝手に回っているが、法則は一貫している」ための土台。
/// </summary>
/// <remarks>
/// <see cref="System.Random"/> の非公開状態やランタイム実装には依存しない。
/// 乱数アルゴリズムは SplitMix64 に固定されている。
/// </remarks>
public sealed class GameRandom
{
    private const ulong GoldenGamma = 0x9E3779B97F4A7C15UL;
    private const double InverseTwoToThe53 = 1.0 / 9007199254740992.0;

    private ulong _state;

    /// <summary>この乱数源を識別する論理シード。</summary>
    public int Seed { get; }

    /// <summary>使用している、保存形式上の乱数アルゴリズム識別子。</summary>
    public const string Algorithm = "splitmix64-v1";

    public GameRandom(int seed)
        : this(seed, SeedToInitialState(seed))
    {
    }

    private GameRandom(int seed, ulong state)
    {
        Seed = seed;
        _state = state;
    }

    /// <summary>現在の状態から乱数源を復元する。</summary>
    public static GameRandom FromState(GameRandomState state)
    {
        EnsureCompatibleAlgorithm(state);
        return new GameRandom(state.Seed, state.State);
    }

    /// <summary>現在の状態を取得する。次の呼び出し前に保存すれば完全に再開できる。</summary>
    public GameRandomState GetState() => new(Seed, _state);

    /// <summary><see cref="GetState"/> の、保存処理向け別名。</summary>
    public GameRandomState CaptureState() => GetState();

    /// <summary>以前に取得した状態へ戻す。</summary>
    /// <exception cref="ArgumentException">別シードの状態が渡された場合。</exception>
    public void RestoreState(GameRandomState state)
    {
        EnsureCompatibleAlgorithm(state);
        if (state.Seed != Seed)
        {
            throw new ArgumentException(
                $"乱数状態のシード {state.Seed} は、この乱数源のシード {Seed} と一致しません。",
                nameof(state));
        }

        _state = state.State;
    }

    /// <summary>0.0 以上 1.0 未満。</summary>
    public double NextDouble() => (NextUInt64() >> 11) * InverseTwoToThe53;

    /// <summary>min 以上 max 未満。</summary>
    public double Range(double min, double max) => min + (max - min) * NextDouble();

    /// <summary>min 以上 maxExclusive 未満の整数。</summary>
    public int Range(int min, int maxExclusive)
    {
        if (min > maxExclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "maxExclusive は min 以上である必要があります。");
        }

        if (min == maxExclusive)
            return min;

        // 差は最大 uint.MaxValue。剰余バイアスを避けるため棄却法を使う。
        uint range = checked((uint)((long)maxExclusive - min));
        uint threshold = unchecked(0U - range) % range;
        uint sample;
        do
        {
            sample = NextUInt32();
        }
        while (sample < threshold);

        return checked((int)((long)min + sample % range));
    }

    /// <summary>確率 p で true。</summary>
    public bool Chance(double p) => NextDouble() < p;

    /// <summary>平均 0・標準偏差 1 の正規乱数 (Box-Muller)。</summary>
    public double NextGaussian()
    {
        double u1 = 1.0 - NextDouble();
        double u2 = 1.0 - NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    /// <summary>1.0 を中心に ±spread 程度で揺らぐ係数。生物の「ばらつき」用。</summary>
    public double Jitter(double spread) => Math.Max(0.0, 1.0 + NextGaussian() * spread);

    public T Pick<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
            throw new ArgumentException("空のコレクションからは選択できません。", nameof(items));

        return items[Range(0, items.Count)];
    }

    /// <summary>
    /// ルートシードとは独立した seedMaterial から派生ストリームを作る。
    /// RandomStreams だけが名前付きストリーム生成に使用する。
    /// </summary>
    internal static GameRandom CreateDerived(int rootSeed, ulong seedMaterial) =>
        new(rootSeed, Mix(seedMaterial ^ GoldenGamma));

    private static ulong SeedToInitialState(int seed)
    {
        // int の全ビットを保ったまま 64-bit 空間へ拡散する。
        ulong bits = unchecked((uint)seed);
        return Mix(bits ^ 0xD1B54A32D192ED03UL);
    }

    private uint NextUInt32() => (uint)(NextUInt64() >> 32);

    private static void EnsureCompatibleAlgorithm(GameRandomState state)
    {
        if (!string.Equals(state.Algorithm, Algorithm, StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                $"乱数状態のアルゴリズム '{state.Algorithm}' には対応していません。" +
                $" 対応アルゴリズムは '{Algorithm}' です。");
        }
    }

    private ulong NextUInt64()
    {
        _state = unchecked(_state + GoldenGamma);
        return Mix(_state);
    }

    private static ulong Mix(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        return value ^ (value >> 31);
    }
}
