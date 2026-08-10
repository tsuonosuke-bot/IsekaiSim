using System.Text;

namespace IsekaiSim.Core.Sim;

/// <summary>名前付き乱数ストリーム一つ分の保存状態。</summary>
public readonly record struct NamedRandomStreamState(string Name, GameRandomState State);

/// <summary>名前付き乱数ストリーム群の保存状態。</summary>
public sealed record RandomStreamsState(int RootSeed, NamedRandomStreamState[] Streams);

/// <summary>
/// ルートシードから、用途ごとに独立した決定論的乱数ストリームを提供する。
/// ある用途で乱数消費量が変わっても、別用途の乱数列には影響しない。
/// </summary>
public sealed class RandomStreams
{
    public const string EcologyName = "ecology";
    public const string ClimateName = "climate";
    public const string BlightName = "blight";
    public const string CombatName = "combat";
    public const string PartyPrefix = "party:";
    public const string PartyCombatSuffix = ":combat";
    public const string PartyEncounterSuffix = ":encounter";

    private const ulong FnvOffsetBasis64 = 0xCBF29CE484222325UL;
    private const ulong FnvPrime64 = 0x100000001B3UL;
    private const ulong RootDomainSeparator = 0xA0761D6478BD642FUL;

    private readonly Dictionary<string, GameRandom> _streams = new(StringComparer.Ordinal);

    public int RootSeed { get; }

    public RandomStreams(int rootSeed)
    {
        RootSeed = rootSeed;
    }

    public GameRandom Ecology => Get(EcologyName);
    public GameRandom Climate => Get(ClimateName);
    public GameRandom Blight => Get(BlightName);
    public GameRandom Combat => Get(CombatName);

    /// <summary>指定したパーティーだけが消費する乱数ストリームを返す。</summary>
    public GameRandom Party(string partyId)
    {
        ValidatePartyId(partyId);
        return Get(PartyPrefix + partyId);
    }

    /// <summary><see cref="Party"/> の説明的な別名。</summary>
    public GameRandom ForParty(string partyId) => Party(partyId);

    /// <summary>
    /// 指定したパーティーの戦闘だけが消費する乱数ストリームを返す。
    /// 別パーティーの遭遇や戦闘で乱数消費量が変わっても、この戦闘列には影響しない。
    /// </summary>
    public GameRandom PartyCombat(string partyId)
    {
        ValidatePartyId(partyId);
        return Get(PartyPrefix + partyId + PartyCombatSuffix);
    }

    /// <summary>指定したパーティーの遭遇選択だけが消費する乱数ストリームを返す。</summary>
    public GameRandom PartyEncounter(string partyId)
    {
        ValidatePartyId(partyId);
        return Get(PartyPrefix + partyId + PartyEncounterSuffix);
    }

    private static void ValidatePartyId(string partyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partyId);
        if (partyId.Contains(':'))
            throw new ArgumentException("パーティーIDに ':' は使用できません。", nameof(partyId));
    }

    /// <summary>
    /// 任意の名前付きストリームを返す。同じ名前には同じインスタンスを返す。
    /// 名前は大文字小文字を区別する。
    /// </summary>
    public GameRandom Get(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (_streams.TryGetValue(name, out GameRandom? stream))
            return stream;

        stream = CreateStream(name);
        _streams.Add(name, stream);
        return stream;
    }

    /// <summary>現在までに生成された全ストリームの状態を名前順で保存する。</summary>
    public RandomStreamsState CaptureState()
    {
        NamedRandomStreamState[] states = _streams
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new NamedRandomStreamState(pair.Key, pair.Value.CaptureState()))
            .ToArray();

        return new RandomStreamsState(RootSeed, states);
    }

    /// <summary><see cref="CaptureState"/> の短い別名。</summary>
    public RandomStreamsState GetState() => CaptureState();

    /// <summary>
    /// 保存状態をこのストリーム群へ復元する。
    /// 保存時点に存在しなかったストリームは除去される。
    /// </summary>
    public void RestoreState(RandomStreamsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.RootSeed != RootSeed)
        {
            throw new ArgumentException(
                $"乱数ストリーム状態のルートシード {state.RootSeed} は、このルートシード {RootSeed} と一致しません。",
                nameof(state));
        }

        if (state.Streams is null)
            throw new ArgumentException("乱数ストリーム状態に Streams がありません。", nameof(state));

        // 先に全件を検証し、壊れたセーブで一部だけ状態が書き換わるのを防ぐ。
        var validated = new Dictionary<string, (GameRandomState State, GameRandom Stream)>(StringComparer.Ordinal);
        foreach (NamedRandomStreamState saved in state.Streams)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(saved.Name);
            if (saved.State.Seed != RootSeed)
            {
                throw new ArgumentException(
                    $"乱数ストリーム '{saved.Name}' のシード {saved.State.Seed} は、ルートシード {RootSeed} と一致しません。",
                    nameof(state));
            }

            GameRandom restored = GameRandom.FromState(saved.State);
            if (!validated.TryAdd(saved.Name, (saved.State, restored)))
                throw new ArgumentException($"乱数ストリーム名 '{saved.Name}' が重複しています。", nameof(state));
        }

        foreach ((string name, (GameRandomState randomState, GameRandom restored)) in validated)
        {
            if (_streams.TryGetValue(name, out GameRandom? existing))
                existing.RestoreState(randomState);
            else
                _streams.Add(name, restored);
        }

        foreach (string name in _streams.Keys.Where(name => !validated.ContainsKey(name)).ToArray())
            _streams.Remove(name);
    }

    /// <summary>保存状態から新しい名前付きストリーム群を作る。</summary>
    public static RandomStreams FromState(RandomStreamsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var streams = new RandomStreams(state.RootSeed);
        streams.RestoreState(state);
        return streams;
    }

    private GameRandom CreateStream(string name)
    {
        ulong nameHash = StableNameHash(name);
        ulong rootBits = unchecked((uint)RootSeed);
        ulong rootMaterial = unchecked(rootBits * RootDomainSeparator);
        ulong seedMaterial = nameHash ^ RotateLeft(rootMaterial, 29) ^ RootDomainSeparator;
        return GameRandom.CreateDerived(RootSeed, seedMaterial);
    }

    private static ulong StableNameHash(string name)
    {
        ulong hash = FnvOffsetBasis64;
        foreach (byte value in Encoding.UTF8.GetBytes(name))
        {
            hash ^= value;
            hash = unchecked(hash * FnvPrime64);
        }

        return hash;
    }

    private static ulong RotateLeft(ulong value, int count) =>
        (value << count) | (value >> (64 - count));
}
