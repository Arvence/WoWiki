using System.Text.Json;

namespace WoWiki.Assistant.Api;

internal sealed class GameContentClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
    };

    internal Task<IReadOnlyList<ClassRecord>> GetClassesAsync(CancellationToken cancellationToken) =>
        GetRecordsAsync<ClassRecord>("classes", record => record.Roles?.Any(string.IsNullOrWhiteSpace) != true, cancellationToken);

    internal Task<IReadOnlyList<DungeonRecord>> GetDungeonsAsync(CancellationToken cancellationToken) =>
        GetRecordsAsync<DungeonRecord>("dungeons", record => record.PlayerLimit > 0 && record.Bosses?.Any(string.IsNullOrWhiteSpace) != true, cancellationToken);

    internal Task<IReadOnlyList<QuestRecord>> GetQuestsAsync(CancellationToken cancellationToken) =>
        GetRecordsAsync<QuestRecord>("quests", record => record.Faction is "Alliance" or "Horde" or "Both"
            && record.RequiredLevel >= 1 && record.Level >= record.RequiredLevel && record.Level <= 60
            && !string.IsNullOrWhiteSpace(record.Zone) && !string.IsNullOrWhiteSpace(record.Giver)
            && !string.IsNullOrWhiteSpace(record.Objective) && record.RewardOptions is not null
            && record.RewardOptions.All(reward => reward is not null && !string.IsNullOrWhiteSpace(reward.Name)), cancellationToken);

    internal Task<IReadOnlyList<ItemRecord>> GetItemsAsync(CancellationToken cancellationToken) =>
        GetRecordsAsync<ItemRecord>("items", record => !string.IsNullOrWhiteSpace(record.Source)
            && !string.IsNullOrWhiteSpace(record.Type) && record.RequiredLevel >= 0 && record.ItemLevel >= 0, cancellationToken);

    private async Task<IReadOnlyList<T>> GetRecordsAsync<T>(string collection, Func<T, bool> validFields, CancellationToken cancellationToken) where T : class, IGameRecord
    {
        T?[]? records;
        try
        {
            records = await httpClient.GetFromJsonAsync<T?[]>($"/api/{collection}", JsonOptions, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException($"The {collection} feed is malformed.", exception);
        }

        if (records is null)
        {
            throw new InvalidDataException($"The {collection} feed must contain an array.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<T>(records.Length);
        foreach (var record in records)
        {
            if (record is null || string.IsNullOrEmpty(record.Id)
                || record.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))
                || string.IsNullOrWhiteSpace(record.Name)
                || !validFields(record))
            {
                throw new InvalidDataException($"The {collection} feed contains an invalid record.");
            }

            if (!ids.Add(record.Id))
            {
                throw new InvalidDataException($"The {collection} feed contains a duplicate ID.");
            }

            valid.Add(record);
        }

        return valid.OrderBy(record => record.Id, StringComparer.Ordinal).ToArray();
    }
}

internal interface IGameRecord
{
    string Id { get; }
    string Name { get; }
}

internal sealed record ClassRecord(string Id, string Name, string[]? Roles, string? Resource, string? Armor, string? Description) : IGameRecord;
internal sealed record DungeonRecord(string Id, string Name, string? Location, string? LevelRange, int PlayerLimit, string[]? Bosses, string? Description) : IGameRecord;
internal sealed record QuestRecord(string Id, string Name, string Zone, string Faction, int Level, int RequiredLevel, string Giver, string Objective,
    string? Dungeon, string? Prerequisite, QuestReward[] RewardOptions) : IGameRecord;
internal sealed record QuestReward(string Name, string? ItemId);
internal sealed record ItemRecord(string Id, string Name, string Type, int ItemLevel, int RequiredLevel, string Source, ItemAcquisition? Acquisition) : IGameRecord;
internal sealed record ItemAcquisition(string Kind, string? QuestId, string? Dungeon, string? Boss, string? Profession, int? Skill, RecipeMaterial[]? Materials);
internal sealed record RecipeMaterial(string Name, int Quantity);
