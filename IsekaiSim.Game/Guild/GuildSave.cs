using System.Text.Json;
using System.Text.Json.Serialization;
using IsekaiSim.Core.Sim;
using IsekaiSim.Game.Campaign;
using IsekaiSim.Game.Content;

namespace IsekaiSim.Game.Guild;

/// <summary>世界、遠征、依頼板、帰還報告を同じ時点へ復元する保存形式。</summary>
public sealed record GuildSave
{
    public const int CurrentFormatVersion = 1;

    public required int FormatVersion { get; init; }
    public required CampaignSave Campaign { get; init; }
    public required int Treasury { get; init; }
    public required int BoardCapacity { get; init; }
    public required int NextRequestNumber { get; init; }
    public required int NextReportNumber { get; init; }
    public required int NextBeliefNumber { get; init; }
    public required long NextEventSequence { get; init; }
    public required AutonomousPartyProfile[] PartyProfiles { get; init; }
    public required GuildRequestState[] Requests { get; init; }
    public required SurveyMissionState[] SurveyMissions { get; init; }
    public required GuildBelief[] Beliefs { get; init; }
    public required GuildReport[] Reports { get; init; }
    public required GuildPlayerEvent[] Events { get; init; }

    public static GuildSave Capture(GuildSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.CaptureSave();
    }

    public GuildSession RestoreInto(
        WorldState initializedWorld,
        IEnumerable<MonsterDefinition> monsters)
    {
        ArgumentNullException.ThrowIfNull(initializedWorld);
        ArgumentNullException.ThrowIfNull(monsters);
        if (FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException(
                $"Guild save format {FormatVersion} is unsupported; expected {CurrentFormatVersion}.");
        if (Campaign is null || PartyProfiles is null || Requests is null || SurveyMissions is null ||
            Beliefs is null || Reports is null || Events is null)
            throw new InvalidDataException("Guild save is incomplete.");
        if (Treasury < 0 || BoardCapacity < 1)
            throw new InvalidDataException("Guild save has invalid treasury or board capacity.");

        MonsterDefinition[] catalog = monsters.ToArray();
        SimulationSave rollback = SimulationSave.Capture(new Simulation(initializedWorld));
        try
        {
            CampaignSession campaign = Campaign.RestoreInto(initializedWorld, catalog);
            var session = new GuildSession(campaign, catalog, PartyProfiles, Treasury, BoardCapacity);
            session.RestoreGuildState(this);
            return session;
        }
        catch
        {
            _ = rollback.RestoreInto(initializedWorld);
            throw;
        }
    }
}

public static class GuildSaveSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(GuildSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return JsonSerializer.Serialize(GuildSave.Capture(session), Options);
    }

    public static GuildSave Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            return JsonSerializer.Deserialize<GuildSave>(json, Options)
                ?? throw new InvalidDataException("Guild save could not be read.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Guild save JSON is invalid.", exception);
        }
    }

    public static void SaveToFile(GuildSession session, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, Serialize(session));
    }

    public static GuildSession LoadFromFile(
        string path,
        Func<int, WorldState> worldFactory,
        IEnumerable<MonsterDefinition> monsters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(worldFactory);
        ArgumentNullException.ThrowIfNull(monsters);
        GuildSave save = Deserialize(File.ReadAllText(path));
        WorldState world = worldFactory(save.Campaign.Simulation.RootSeed)
            ?? throw new InvalidDataException("World factory returned null.");
        return save.RestoreInto(world, monsters);
    }
}
