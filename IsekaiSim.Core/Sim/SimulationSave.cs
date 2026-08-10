using System.Text.Json;
using System.Text.Json.Serialization;
using IsekaiSim.Core.Chronicle;
using IsekaiSim.Core.Ecology;
using IsekaiSim.Core.World;

namespace IsekaiSim.Core.Sim;

public sealed record PopulationRuntimeState(
    string SpeciesId,
    double Count,
    double Satiation,
    double Baseline,
    int TicksEstablished,
    double LastBirths,
    double LastDeaths,
    double LastPredationLoss,
    double LastEmigrants,
    double LastImmigrants);

public sealed record RegionRuntimeState(
    string RegionId,
    double Fertility,
    double Nutrients,
    double BlightLevel,
    double Cultivation,
    ClimateState CurrentClimate,
    PopulationRuntimeState[] Populations);

public sealed record WorldRuntimeState(
    int SettlingUntilYear,
    double InitialTotalMass,
    double CumulativeNutrientInflow,
    string[] SpeciesIds,
    Dictionary<string, int> GloballyExtinct,
    RegionRuntimeState[] Regions);

/// <summary>
/// シミュレーションを同じ未来へ完全に再開するための保存状態。
/// コンテンツ定義そのものは含めず、同じマスターデータで組み立てた世界へ適用する。
/// </summary>
public sealed record SimulationSave
{
    public const int CurrentFormatVersion = 1;

    public required int FormatVersion { get; init; }
    public required string RandomAlgorithm { get; init; }
    public required int RootSeed { get; init; }
    public required string ContentFingerprint { get; init; }
    public required WorldClockState WorldClock { get; init; }
    public required CampaignClockState CampaignClock { get; init; }
    public required RandomStreamsState RandomStreams { get; init; }
    public required ClimateSystemState Climate { get; init; }
    public required BlightSystemState Blight { get; init; }
    public required CultivationSystemState Cultivation { get; init; }
    public required ChronicleWatcherState Watcher { get; init; }
    public required ChronicleState Chronicle { get; init; }
    public required WorldRuntimeState World { get; init; }

    public static SimulationSave Capture(Simulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        WorldState world = simulation.World;

        RegionRuntimeState[] regions = world.Map.Regions
            .Select(region => new RegionRuntimeState(
                region.Id,
                region.Fertility,
                region.Nutrients,
                region.BlightLevel,
                region.Cultivation,
                region.CurrentClimate,
                // 生態処理は現在 Dictionary の挿入順で個体群を走査する。
                // ここをID順へ並べ替えると、再開後だけ乱数の割り当て先が変わるため、
                // 保存時の順序をそのまま復元する。
                region.Populations.Values
                    .Select(pop => new PopulationRuntimeState(
                        pop.Species.Id,
                        pop.Count,
                        pop.Satiation,
                        pop.Baseline,
                        pop.TicksEstablished,
                        pop.LastBirths,
                        pop.LastDeaths,
                        pop.LastPredationLoss,
                        pop.LastEmigrants,
                        pop.LastImmigrants))
                    .ToArray()))
            .ToArray();

        var extinct = world.GloballyExtinct
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        return new SimulationSave
        {
            FormatVersion = CurrentFormatVersion,
            RandomAlgorithm = GameRandom.Algorithm,
            RootSeed = world.RandomStreams.RootSeed,
            ContentFingerprint = world.ContentFingerprint,
            WorldClock = world.Clock.CaptureState(),
            CampaignClock = simulation.Timeline.CaptureState(),
            RandomStreams = world.RandomStreams.CaptureState(),
            Climate = world.Climate.CaptureState(),
            Blight = simulation.Blight.CaptureState(),
            Cultivation = simulation.Cultivation.CaptureState(),
            Watcher = simulation.Watcher.CaptureState(),
            Chronicle = world.Chronicle.CaptureState(),
            World = new WorldRuntimeState(
                world.SettlingUntilYear,
                world.InitialTotalMass,
                world.CumulativeNutrientInflow,
                world.Species.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                extinct,
                regions),
        };
    }

    /// <summary>同じマスターデータから作った初期世界へ保存状態を適用する。</summary>
    public Simulation RestoreInto(WorldState initializedWorld)
    {
        ArgumentNullException.ThrowIfNull(initializedWorld);
        ValidateHeader(initializedWorld);
        ValidateContent(initializedWorld);

        initializedWorld.Clock.RestoreState(WorldClock);
        initializedWorld.RandomStreams.RestoreState(RandomStreams);
        initializedWorld.Climate.RestoreState(Climate);

        if (World.SettlingUntilYear < 0 ||
            !IsFiniteNonNegative(World.InitialTotalMass) ||
            !IsFiniteNonNegative(World.CumulativeNutrientInflow))
        {
            throw new InvalidDataException("世界全体の保存状態に不正な値があります。");
        }

        initializedWorld.SettlingUntilYear = World.SettlingUntilYear;
        initializedWorld.InitialTotalMass = World.InitialTotalMass;
        initializedWorld.CumulativeNutrientInflow = World.CumulativeNutrientInflow;

        initializedWorld.GloballyExtinct.Clear();
        foreach ((string speciesId, int year) in World.GloballyExtinct)
        {
            if (initializedWorld.FindSpecies(speciesId) is null || year < 1)
                throw new InvalidDataException($"絶滅記録 '{speciesId}' が不正です。");
            initializedWorld.GloballyExtinct.Add(speciesId, year);
        }

        foreach (RegionRuntimeState savedRegion in World.Regions)
        {
            Region region = initializedWorld.Map.Find(savedRegion.RegionId)
                ?? throw new InvalidDataException($"保存地域 '{savedRegion.RegionId}' がマスターにありません。");
            ValidateRegion(savedRegion);

            region.Fertility = savedRegion.Fertility;
            region.Nutrients = savedRegion.Nutrients;
            region.BlightLevel = savedRegion.BlightLevel;
            region.Cultivation = savedRegion.Cultivation;
            region.CurrentClimate = savedRegion.CurrentClimate;
            region.Populations.Clear();

            foreach (PopulationRuntimeState savedPopulation in savedRegion.Populations)
            {
                ValidatePopulation(savedPopulation);
                SpeciesDefinition species = initializedWorld.FindSpecies(savedPopulation.SpeciesId)
                    ?? throw new InvalidDataException(
                        $"保存個体群 '{savedPopulation.SpeciesId}' がマスターにありません。");

                var population = new PopulationState
                {
                    Species = species,
                    Count = savedPopulation.Count,
                    Satiation = savedPopulation.Satiation,
                    Baseline = savedPopulation.Baseline,
                    TicksEstablished = savedPopulation.TicksEstablished,
                };
                population.RestoreFlows(
                    savedPopulation.LastBirths,
                    savedPopulation.LastDeaths,
                    savedPopulation.LastPredationLoss,
                    savedPopulation.LastEmigrants,
                    savedPopulation.LastImmigrants);
                if (!region.Populations.TryAdd(species.Id, population))
                    throw new InvalidDataException($"地域 '{region.Id}' の個体群 '{species.Id}' が重複しています。");
            }
        }

        initializedWorld.Chronicle.RestoreState(Chronicle);

        BlightSystem blight = BlightSystem.FromState(initializedWorld.RandomStreams.Blight, Blight);
        CultivationSystem cultivation = CultivationSystem.FromState(Cultivation);
        ChronicleWatcher watcher = ChronicleWatcher.FromState(Watcher);
        var timeline = new CampaignClock(CampaignClock);
        return new Simulation(initializedWorld, blight, watcher, cultivation, timeline);
    }

    private void ValidateHeader(WorldState initializedWorld)
    {
        if (FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException(
                $"セーブ形式 {FormatVersion} は未対応です。対応形式は {CurrentFormatVersion} です。");
        if (!string.Equals(RandomAlgorithm, GameRandom.Algorithm, StringComparison.Ordinal))
            throw new InvalidDataException(
                $"乱数アルゴリズム '{RandomAlgorithm}' は未対応です。期待値は '{GameRandom.Algorithm}' です。");
        if (RootSeed != initializedWorld.RandomStreams.RootSeed || RandomStreams.RootSeed != RootSeed)
            throw new InvalidDataException("セーブと初期世界のルートシードが一致しません。");
        if (string.IsNullOrWhiteSpace(ContentFingerprint) ||
            !string.Equals(ContentFingerprint, initializedWorld.ContentFingerprint, StringComparison.Ordinal))
        {
            throw new InvalidDataException("セーブと初期世界のマスターデータが一致しません。");
        }
    }

    private void ValidateContent(WorldState initializedWorld)
    {
        if (World.SpeciesIds is null || World.GloballyExtinct is null || World.Regions is null)
            throw new InvalidDataException("世界の保存状態が欠落しています。");

        string[] currentSpecies = initializedWorld.Species.Keys
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        string[] savedSpecies = World.SpeciesIds
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (!currentSpecies.SequenceEqual(savedSpecies, StringComparer.Ordinal))
            throw new InvalidDataException("セーブとマスターの種定義が一致しません。");

        string[] currentRegions = initializedWorld.Map.Regions
            .Select(region => region.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        string[] savedRegions = World.Regions
            .Select(region => region.RegionId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (!currentRegions.SequenceEqual(savedRegions, StringComparer.Ordinal))
            throw new InvalidDataException("セーブとマスターの地域定義が一致しません。");
    }

    private static void ValidateRegion(RegionRuntimeState state)
    {
        if (string.IsNullOrWhiteSpace(state.RegionId) || state.Populations is null ||
            !IsFiniteNonNegative(state.Fertility) ||
            !IsFiniteNonNegative(state.Nutrients) ||
            !IsFiniteUnit(state.BlightLevel) ||
            !IsFiniteUnit(state.Cultivation) ||
            !double.IsFinite(state.CurrentClimate.Temperature) ||
            !IsFiniteNonNegative(state.CurrentClimate.Rainfall))
        {
            throw new InvalidDataException($"地域 '{state.RegionId}' の保存状態が不正です。");
        }
    }

    private static void ValidatePopulation(PopulationRuntimeState state)
    {
        if (string.IsNullOrWhiteSpace(state.SpeciesId) ||
            !IsFiniteNonNegative(state.Count) ||
            !IsFiniteUnit(state.Satiation) ||
            !IsFiniteNonNegative(state.Baseline) ||
            state.TicksEstablished < 0 ||
            !IsFiniteNonNegative(state.LastBirths) ||
            !IsFiniteNonNegative(state.LastDeaths) ||
            !IsFiniteNonNegative(state.LastPredationLoss) ||
            !IsFiniteNonNegative(state.LastEmigrants) ||
            !IsFiniteNonNegative(state.LastImmigrants))
        {
            throw new InvalidDataException($"個体群 '{state.SpeciesId}' の保存状態が不正です。");
        }
    }

    private static bool IsFiniteNonNegative(double value) => double.IsFinite(value) && value >= 0.0;
    private static bool IsFiniteUnit(double value) => double.IsFinite(value) && value is >= 0.0 and <= 1.0;
}

public static class SimulationSaveSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(Simulation simulation) =>
        JsonSerializer.Serialize(SimulationSave.Capture(simulation), Options);

    public static SimulationSave Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            return JsonSerializer.Deserialize<SimulationSave>(json, Options)
                ?? throw new InvalidDataException("セーブデータを読み取れませんでした。");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("セーブデータのJSONが不正です。", ex);
        }
    }

    public static void SaveToFile(Simulation simulation, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, Serialize(simulation));
    }

    public static Simulation LoadFromFile(string path, Func<int, WorldState> worldFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(worldFactory);
        SimulationSave save = Deserialize(File.ReadAllText(path));
        WorldState world = worldFactory(save.RootSeed)
            ?? throw new InvalidDataException("世界ファクトリがnullを返しました。");
        return save.RestoreInto(world);
    }
}
