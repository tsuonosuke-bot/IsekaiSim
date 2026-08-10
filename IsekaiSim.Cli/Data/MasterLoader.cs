using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;

namespace IsekaiSim.Cli.Data;

/// <summary>
/// JSON から世界の定義を読む。
/// 定義とドメインモデルを同じ型で扱い、調整のたびにDTOを書き換える手間をなくしている。
/// </summary>
public static class MasterLoader
{
    /// <summary>世界が釣り合いへ落ち着くまでの猶予。この間は歴史も絶滅も記録しない。</summary>
    public const int SettlingYears = 25;

    private static readonly string[] MasterFileNames =
    [
        "regions.json",
        "species.json",
        "seeds.json",
        "monster_roster.json",
    ];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private sealed class RegionFile
    {
        public List<Region> Regions { get; set; } = new();
    }

    private sealed class SpeciesFile
    {
        public List<SpeciesDefinition> Species { get; set; } = new();
    }

    private sealed class SeedFile
    {
        public List<SeedEntry> Seeds { get; set; } = new();
    }

    private sealed class MonsterFile
    {
        public List<MonsterEntry> Monsters { get; set; } = new();
    }

    public static IReadOnlyList<Region> LoadRegions(string dataDirectory) =>
        Read<RegionFile>(Path.Combine(dataDirectory, "regions.json")).Regions;

    public static IReadOnlyList<SpeciesDefinition> LoadSpecies(string dataDirectory) =>
        Read<SpeciesFile>(Path.Combine(dataDirectory, "species.json")).Species;

    public static IReadOnlyList<SeedEntry> LoadSeeds(string dataDirectory) =>
        Read<SeedFile>(Path.Combine(dataDirectory, "seeds.json")).Seeds;

    public static IReadOnlyList<MonsterEntry> LoadMonsters(string dataDirectory) =>
        Read<MonsterFile>(Path.Combine(dataDirectory, "monster_roster.json")).Monsters;

    private static T Read<T>(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"データファイルが見つかりません: {path}", path);
        }

        string json = File.ReadAllText(path);
        var result = JsonSerializer.Deserialize<T>(json, Options);
        if (result is null)
        {
            throw new InvalidDataException($"データファイルを読めませんでした: {path}");
        }

        return result;
    }

    /// <summary>
    /// 世界の定義に使う全JSONをファイル名順に連結したSHA-256。
    /// 空白やコメントだけの変更も別版として扱う、保守的な互換性判定である。
    /// </summary>
    public static string ComputeContentFingerprint(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (string fileName in MasterFileNames.Order(StringComparer.Ordinal))
        {
            string path = Path.Combine(dataDirectory, fileName);
            if (!File.Exists(path))
                throw new FileNotFoundException($"データファイルが見つかりません: {path}", path);

            hash.AppendData(Encoding.UTF8.GetBytes(fileName));
            hash.AppendData([0]);
            hash.AppendData(File.ReadAllBytes(path));
            hash.AppendData([0]);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>読み込んだ定義から世界を組み立てる。</summary>
    public static WorldState BuildWorld(string dataDirectory, int seed, Action<string>? warn = null)
    {
        var regions = LoadRegions(dataDirectory);
        var species = LoadSpecies(dataDirectory);
        var seeds = LoadSeeds(dataDirectory);

        var randomStreams = new RandomStreams(seed);

        var world = new WorldState
        {
            Map = new WorldMap(regions),
            Species = species.ToDictionary(s => s.Id, s => s),
            Clock = new WorldClock(startYear: 1),
            RandomStreams = randomStreams,
            ContentFingerprint = ComputeContentFingerprint(dataDirectory),
            Climate = new ClimateSystem(randomStreams.Climate),
            Chronicle = new IsekaiSim.Core.Chronicle.Chronicle
            {
                // 開闢直後の揺れは初期値の都合であって歴史ではない
                SuppressBeforeYear = SettlingYears,
            },
            SettlingUntilYear = SettlingYears,
        };

        // 隣接関係の張り忘れは歴史を不自然にするので、ここで気付けるようにする
        foreach (var region in world.Map.Regions)
        {
            foreach (var link in region.Links)
            {
                if (world.Map.Find(link.To) is null)
                {
                    throw new InvalidDataException(
                        $"地域 '{region.Id}' が未定義の隣接地域 '{link.To}' を参照しています。");
                }
            }
        }

        // 戦闘上の姿と生態系の種が食い違うと、遭遇層を作った瞬間に破綻する。
        // まだ誰も戦わないうちに、リンクだけは通しておく。
        foreach (var monster in LoadMonsters(dataDirectory))
        {
            if (world.FindSpecies(monster.SpeciesId) is null)
            {
                throw new InvalidDataException(
                    $"モンスター '{monster.Id}' が未定義の種 '{monster.SpeciesId}' を指しています。");
            }
        }

        WorldSeeder.Seed(world, seeds, warn);
        return world;
    }
}
