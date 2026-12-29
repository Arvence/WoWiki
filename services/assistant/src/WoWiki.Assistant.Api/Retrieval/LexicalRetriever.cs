using System.Text.RegularExpressions;

namespace WoWiki.Assistant.Api.Retrieval;

internal static class LexicalRetriever
{
    internal const int ResultLimit = 3;
    private const int ExactTitleWeight = 100;
    private const int ExactFieldWeight = 10;
    private const int TitleKeywordWeight = 4;
    private const int TextKeywordWeight = 1;

    private static readonly Regex Possessive = new(@"['’]s\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Words = new(@"[\p{L}\p{Nd}]+");
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "both", "can", "do", "does", "for", "from", "how", "i", "in",
        "is", "it", "me", "of", "on", "or", "that", "the", "to", "we", "what", "when", "which", "who", "with",
        "would", "you", "your",
    };

    internal static IReadOnlyList<SearchHit> Rank(string question, IEnumerable<SearchDocument> documents, int limit = ResultLimit)
    {
        var words = Tokenize(question);
        if (words.Length == 0)
        {
            return [];
        }

        var phrase = $" {string.Join(' ', words)} ";
        var keywords = words.Where(word => !StopWords.Contains(word)).ToHashSet(StringComparer.Ordinal);
        return documents.Select(document => Score(document, phrase, keywords))
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.HasExactTitle)
            .ThenByDescending(hit => hit.Score)
            .ThenBy(hit => hit.Document.SourceId, StringComparer.Ordinal)
            .Take(limit)
            .ToArray();
    }

    private static SearchHit Score(SearchDocument document, string question, HashSet<string> keywords)
    {
        var matches = new List<SearchMatch>();
        var titleWords = Tokenize(document.Title);
        var title = string.Join(' ', titleWords);
        var exactTitle = ContainsPhrase(question, title)
            || (document.TitleAlias is { } alias && ContainsPhrase(question, string.Join(' ', Tokenize(alias))));
        if (exactTitle)
        {
            matches.Add(new SearchMatch("name", [title], ExactTitleWeight));
        }
        else
        {
            AddMatch(matches, "name", titleWords.Where(keywords.Contains), TitleKeywordWeight);
        }

        foreach (var field in document.Fields)
        {
            if (field.ExactTerms is { } terms)
            {
                AddMatch(matches, field.Name, terms.Select(term => string.Join(' ', Tokenize(term)))
                    .Where(term => ContainsPhrase(question, term)), ExactFieldWeight);
            }
            else
            {
                AddMatch(matches, field.Name, Tokenize(field.Text).Where(keywords.Contains), TextKeywordWeight);
            }
        }

        return new SearchHit(document, matches.Sum(match => match.Score), exactTitle, matches);
    }

    private static void AddMatch(List<SearchMatch> matches, string field, IEnumerable<string> terms, int weight)
    {
        var uniqueTerms = terms.Distinct(StringComparer.Ordinal).ToArray();
        if (uniqueTerms.Length > 0)
        {
            matches.Add(new SearchMatch(field, uniqueTerms, uniqueTerms.Length * weight));
        }
    }

    private static bool ContainsPhrase(string question, string phrase) =>
        phrase.Length > 0 && question.Contains($" {phrase} ", StringComparison.Ordinal);

    private static string[] Tokenize(string text) => Words.Matches(Possessive.Replace(text, string.Empty))
        .Select(match => match.Value.ToLowerInvariant())
        .ToArray();
}

internal sealed record SearchHit(SearchDocument Document, int Score, bool HasExactTitle, IReadOnlyList<SearchMatch> Matches);

internal sealed record SearchMatch(string Field, IReadOnlyList<string> Terms, int Score);
