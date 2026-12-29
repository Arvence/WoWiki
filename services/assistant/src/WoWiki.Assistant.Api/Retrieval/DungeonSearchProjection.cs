using System.Globalization;

namespace WoWiki.Assistant.Api.Retrieval;

internal static class DungeonSearchProjection
{
    internal static SearchDocument Create(DungeonRecord record)
    {
        var fields = new List<SearchField>();
        AddField("location", record.Location);
        AddField("levelRange", record.LevelRange);
        AddField("playerLimit", record.PlayerLimit.ToString(CultureInfo.InvariantCulture));
        AddField("bosses", record.Bosses is { Length: > 0 } bosses ? string.Join(", ", bosses) : null);
        AddField("description", record.Description);

        var alias = record.Name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? record.Name[4..] : null;
        return new SearchDocument($"dungeons:{record.Id}", record.Name, fields, alias);

        void AddField(string name, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text)) fields.Add(new SearchField(name, text));
        }
    }
}
