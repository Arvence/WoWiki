namespace WoWiki.Assistant.Api.Retrieval;

internal static class ClassSearchProjection
{
    internal static SearchDocument Create(ClassRecord record)
    {
        var fields = new List<SearchField>();
        if (record.Roles is { Length: > 0 } roles)
        {
            fields.Add(new SearchField("roles", string.Join(", ", roles), roles));
        }

        if (!string.IsNullOrWhiteSpace(record.Resource))
        {
            var terms = record.Resource.Split([",", " or "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            fields.Add(new SearchField("resource", record.Resource, terms));
        }

        if (!string.IsNullOrWhiteSpace(record.Armor))
        {
            fields.Add(new SearchField("armor", record.Armor, [record.Armor]));
        }

        if (!string.IsNullOrWhiteSpace(record.Description))
        {
            fields.Add(new SearchField("description", record.Description));
        }

        return new SearchDocument($"classes:{record.Id}", record.Name, fields);
    }
}
