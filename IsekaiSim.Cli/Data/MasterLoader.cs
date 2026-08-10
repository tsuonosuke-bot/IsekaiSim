using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.Sim;
using IsekaiSim.Core.World;
using IsekaiSim.Game.Content;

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
        "adventurers.json",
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
        public List<MonsterDefinition> Monsters { get; set; } = new();
    }

    private sealed class AdventurerFile
    {
        public List<AdventurerDefinition> Adventurers { get; set; } = new();
    }

    public static IReadOnlyList<Region> LoadRegions(string dataDirectory) =>
        Read<RegionFile>(Path.Combine(dataDirectory, "regions.json")).Regions;

    public static IReadOnlyList<SpeciesDefinition> LoadSpecies(string dataDirectory) =>
        Read<SpeciesFile>(Path.Combine(dataDirectory, "species.json")).Species;

    public static IReadOnlyList<SeedEntry> LoadSeeds(string dataDirectory) =>
        Read<SeedFile>(Path.Combine(dataDirectory, "seeds.json")).Seeds;

    public static IReadOnlyList<MonsterDefinition> LoadMonsters(string dataDirectory)
    {
        List<MonsterDefinition> monsters =
            Read<MonsterFile>(Path.Combine(dataDirectory, "monster_roster.json")).Monsters;
        ValidateMonsters(monsters);
        return monsters;
    }

    public static IReadOnlyList<AdventurerDefinition> LoadAdventurers(string dataDirectory)
    {
        List<AdventurerDefinition> adventurers =
            Read<AdventurerFile>(Path.Combine(dataDirectory, "adventurers.json")).Adventurers;
        ValidateAdventurers(adventurers);
        return adventurers;
    }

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

    private static void ValidateMonsters(IReadOnlyList<MonsterDefinition> monsters)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (MonsterDefinition monster in monsters)
        {
            if (string.IsNullOrWhiteSpace(monster.Id))
                throw new InvalidDataException("モンスターIDが空です。");
            if (!ids.Add(monster.Id))
                throw new InvalidDataException($"モンスターID '{monster.Id}' が重複しています。");
            if (string.IsNullOrWhiteSpace(monster.Name))
                throw new InvalidDataException($"モンスター '{monster.Id}' の名前が空です。");
            if (string.IsNullOrWhiteSpace(monster.SpeciesId))
                throw new InvalidDataException($"モンスター '{monster.Id}' の種IDが空です。");
            if (monster.Stats is null)
                throw new InvalidDataException($"モンスター '{monster.Id}' に能力値がありません。");
            if (monster.NaturalAttack is null)
                throw new InvalidDataException($"モンスター '{monster.Id}' に自然攻撃がありません。");
            if (monster.Threat < 1)
                throw new InvalidDataException($"モンスター '{monster.Id}' の脅威度は1以上である必要があります。");
            if (monster.MinRegionPopulation < 0)
                throw new InvalidDataException($"モンスター '{monster.Id}' の出現個体数閾値が負です。");
            CombatAttributesDefinition stats = monster.Stats;
            if (stats.Vitality < 0 || stats.Mental < 0 || stats.Strength < 0 ||
                stats.Agility < 0 || stats.Intelligence < 0 || stats.Constitution < 0)
            {
                throw new InvalidDataException($"モンスター '{monster.Id}' の能力値に負数があります。");
            }
            if (CombatProfileFactory.CanCreate(monster))
                _ = CombatProfileFactory.Create(monster);
        }
    }

    private static void ValidateAdventurers(IReadOnlyList<AdventurerDefinition> adventurers)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (AdventurerDefinition adventurer in adventurers)
        {
            if (string.IsNullOrWhiteSpace(adventurer.Id))
                throw new InvalidDataException("冒険者IDが空です。");
            if (!ids.Add(adventurer.Id))
                throw new InvalidDataException($"冒険者ID '{adventurer.Id}' が重複しています。");
            if (string.IsNullOrWhiteSpace(adventurer.Name))
                throw new InvalidDataException($"冒険者 '{adventurer.Id}' の名前が空です。");
            if (adventurer.Threat < 1)
                throw new InvalidDataException($"冒険者 '{adventurer.Id}' の脅威度は1以上である必要があります。");

            CombatAttributesDefinition stats = adventurer.Stats;
            if (stats.Vitality < 0 || stats.Mental < 0 || stats.Strength < 0 ||
                stats.Agility < 0 || stats.Intelligence < 0 || stats.Constitution < 0)
            {
                throw new InvalidDataException($"冒険者 '{adventurer.Id}' の能力値に負数があります。");
            }

            if (string.IsNullOrWhiteSpace(adventurer.Weapon.Id) ||
                string.IsNullOrWhiteSpace(adventurer.Weapon.Name) ||
                string.IsNullOrWhiteSpace(adventurer.Weapon.DamageDice))
            {
                throw new InvalidDataException($"冒険者 '{adventurer.Id}' の武器定義が不完全です。");
            }
            if (adventurer.Weapon.BasePv < 0 || adventurer.Weapon.MaxStatBonus < 0)
                throw new InvalidDataException($"冒険者 '{adventurer.Id}' の武器数値が負です。");
            if (string.IsNullOrWhiteSpace(adventurer.Armor.Id) ||
                string.IsNullOrWhiteSpace(adventurer.Armor.Name))
            {
                throw new InvalidDataException($"冒険者 '{adventurer.Id}' の防具定義が不完全です。");
            }
            _ = CombatProfileFactory.Create(adventurer);
        }
    }

    /// <summary>
    /// 世界の定義に使う全JSONをファイル名順に連結したSHA-256。
    /// OSのcheckout設定で変わる改行コードだけをLFへ正規化する。
    /// それ以外の空白やコメント変更は別版として扱う、保守的な互換性判定である。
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
            // ReadAllText strips a UTF-8 BOM. Decode the bytes directly so the
            // compatibility fingerprint changes only for line endings, not for
            // any other byte-level master-data difference.
            string content = Encoding.UTF8.GetString(File.ReadAllBytes(path))
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
            hash.AppendData(Encoding.UTF8.GetBytes(content));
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
        // 遠征を始める前に、すべてのリンクを検証しておく。
        foreach (MonsterDefinition monster in LoadMonsters(dataDirectory))
        {
            if (world.FindSpecies(monster.SpeciesId) is null)
            {
                throw new InvalidDataException(
                    $"モンスター '{monster.Id}' が未定義の種 '{monster.SpeciesId}' を指しています。");
            }
        }

        // 冒険者は世界層へ格納しないが、遠征開始後に壊れた定義へ気付くのを避けるため
        // 世界を組み立てる時点で必ず読み、基本検査を通す。
        _ = LoadAdventurers(dataDirectory);

        WorldSeeder.Seed(world, seeds, warn);
        return world;
    }
}
