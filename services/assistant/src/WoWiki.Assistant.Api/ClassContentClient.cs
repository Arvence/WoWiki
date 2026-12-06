using System.Text.Json;

namespace WoWiki.Assistant.Api;

internal sealed class ClassContentClient(HttpClient httpClient)
{
    private const string ListPath = "/api/classes";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
    };

    internal async Task<IReadOnlyList<ClassRecord>> GetClassesAsync(CancellationToken cancellationToken)
    {
        ClassRecord?[]? records;
        try
        {
            records = await httpClient.GetFromJsonAsync<ClassRecord?[]>(ListPath, JsonOptions, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("The class feed is malformed.", exception);
        }

        if (records is null)
        {
            throw new InvalidDataException("The class feed must contain an array.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var classes = new List<ClassRecord>(records.Length);
        foreach (var record in records)
        {
            if (record is null || string.IsNullOrEmpty(record.Id)
                || record.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))
                || string.IsNullOrWhiteSpace(record.Name)
                || record.Roles?.Any(string.IsNullOrWhiteSpace) == true)
            {
                throw new InvalidDataException("The class feed contains an invalid record.");
            }

            if (!ids.Add(record.Id))
            {
                throw new InvalidDataException("The class feed contains a duplicate ID.");
            }

            classes.Add(record);
        }

        return classes.OrderBy(record => record.Id, StringComparer.Ordinal).ToArray();
    }
}

internal sealed record ClassRecord(string Id, string Name, string[]? Roles, string? Resource, string? Armor, string? Description);
