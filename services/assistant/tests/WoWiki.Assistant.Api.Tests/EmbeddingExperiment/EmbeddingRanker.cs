using WoWiki.Assistant.Api.Retrieval;

namespace WoWiki.Assistant.Api.Tests.EmbeddingExperiment;

internal static class EmbeddingRanker
{
    private const int FusionOffset = 60;

    internal static RankedSource[] Rank(EmbeddingVector query, IReadOnlyList<(SearchDocument Document, EmbeddingVector Vector)> documents) =>
        TopResults(documents.Select(document => new RankedSource(document.Document.SourceId, query.CosineSimilarity(document.Vector))));

    internal static RankedSource[] Fuse(IReadOnlyList<string> lexicalIds, IReadOnlyList<string> denseIds)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        AddRanks(lexicalIds);
        AddRanks(denseIds);
        return TopResults(scores.Select(pair => new RankedSource(pair.Key, pair.Value)));

        void AddRanks(IReadOnlyList<string> ids)
        {
            for (var index = 0; index < ids.Count; index++)
            {
                var id = ids[index];
                scores[id] = scores.GetValueOrDefault(id) + 1d / (FusionOffset + index + 1);
            }
        }
    }

    private static RankedSource[] TopResults(IEnumerable<RankedSource> candidates) => candidates
        .OrderByDescending(source => source.Score)
        .ThenBy(source => source.SourceId, StringComparer.Ordinal)
        .Take(LexicalRetriever.ResultLimit)
        .ToArray();
}

internal sealed record RankedSource(string SourceId, double Score);
