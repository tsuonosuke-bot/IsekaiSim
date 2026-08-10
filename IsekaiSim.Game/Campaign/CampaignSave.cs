using System.Text.Json;
using System.Text.Json.Serialization;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Content;
using IsekaiSim.Game.Expeditions;

namespace IsekaiSim.Game.Campaign;

/// <summary>世界と遠征を同じ時点へ戻すキャンペーンセーブ。</summary>
public sealed record CampaignSave
{
    public const int CurrentFormatVersion = 1;

    public required int FormatVersion { get; init; }
    public required SimulationSave Simulation { get; init; }
    public required string MonsterCatalogFingerprint { get; init; }
    public required int NextExpeditionNumber { get; init; }
    public required long NextEventSequence { get; init; }
    public required PartyState[] Parties { get; init; }
    public required ExpeditionRuntimeState[] Expeditions { get; init; }
    public required ExpeditionTruthEvent[] Events { get; init; }
    public required ExpeditionReport[] Reports { get; init; }

    public static CampaignSave Capture(CampaignSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.CaptureSave();
    }

    public CampaignSession RestoreInto(
        WorldState initializedWorld,
        IEnumerable<MonsterDefinition> monsters)
    {
        ArgumentNullException.ThrowIfNull(initializedWorld);
        ArgumentNullException.ThrowIfNull(monsters);
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new InvalidDataException(
                $"Campaign save format {FormatVersion} is unsupported; expected {CurrentFormatVersion}.");
        }
        if (Simulation is null || Parties is null || Expeditions is null || Events is null || Reports is null)
            throw new InvalidDataException("Campaign save is incomplete.");

        MonsterDefinition[] catalog = CampaignSession.SnapshotMonsterCatalog(monsters);
        string catalogFingerprint = CampaignSession.ComputeMonsterCatalogFingerprint(catalog);
        if (string.IsNullOrWhiteSpace(MonsterCatalogFingerprint) ||
            !string.Equals(
                MonsterCatalogFingerprint,
                catalogFingerprint,
                StringComparison.Ordinal))
            throw new InvalidDataException("Campaign save and monster catalog do not match.");

        SimulationSave rollback = SimulationSave.Capture(
            new IsekaiSim.Core.Sim.Simulation(initializedWorld));
        try
        {
            IsekaiSim.Core.Sim.Simulation simulation = Simulation.RestoreInto(initializedWorld);
            var session = new CampaignSession(simulation, catalog);
            session.RestoreCampaignState(this);
            return session;
        }
        catch
        {
            _ = rollback.RestoreInto(initializedWorld);
            throw;
        }
    }
}

public static class CampaignSaveSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(CampaignSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return JsonSerializer.Serialize(CampaignSave.Capture(session), Options);
    }

    public static CampaignSave Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            return JsonSerializer.Deserialize<CampaignSave>(json, Options)
                ?? throw new InvalidDataException("Campaign save could not be read.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Campaign save JSON is invalid.", exception);
        }
    }

    public static void SaveToFile(CampaignSession session, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, Serialize(session));
    }

    public static CampaignSession LoadFromFile(
        string path,
        Func<int, WorldState> worldFactory,
        IEnumerable<MonsterDefinition> monsters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(worldFactory);
        ArgumentNullException.ThrowIfNull(monsters);
        CampaignSave save = Deserialize(File.ReadAllText(path));
        WorldState world = worldFactory(save.Simulation.RootSeed)
            ?? throw new InvalidDataException("World factory returned null.");
        return save.RestoreInto(world, monsters);
    }
}
