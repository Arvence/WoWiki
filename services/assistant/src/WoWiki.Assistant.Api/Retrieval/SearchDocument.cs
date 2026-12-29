namespace WoWiki.Assistant.Api.Retrieval;

internal sealed record SearchDocument(string SourceId, string Title, IReadOnlyList<SearchField> Fields, string? TitleAlias = null)
{
    internal string ToLabeledText() => string.Join('\n', Fields
        .Select(field => $"{field.Name}: {field.Text}")
        .Prepend($"name: {Title}")
        .Prepend($"source: {SourceId}"));
}

internal sealed record SearchField(string Name, string Text, IReadOnlyList<string>? ExactTerms = null);
