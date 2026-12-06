using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WoWiki.Assistant.Api.Retrieval;
using Xunit.Abstractions;

namespace WoWiki.Assistant.Api.Tests.EmbeddingExperiment;

public sealed class OllamaRetrievalComparisonTests(ITestOutputHelper output)
{
    private const string Model = "all-minilm:22m";
    private const string ModelDigest = "1b226e2802dbb772b5fc32a58f103ca1804ef7501331012de126ab22f67475ef";
    private const string CorpusHash = "f9010cb8a0db0f01f6aeb72da776288a480a1d70191b8cbd977343e0aee6dd5b";
    private const string DevelopmentHash = "67b1fb49612dae1198b2e01afe0a299a3d5e72565fea24bc323955f1a29d3a31";
    private const string HeldOutHash = "b6123190a52c471d7bb3776d95847e3468068bcf1b92e6585f4ca4e363d19646";

    [LiveOllamaFact]
    public async Task ComparesLexicalDenseAndHybridOnTheSelectedSet()
    {
        var documents = RetrievalEvaluation.LoadDocuments();
        var split = Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_SPLIT") ?? "dev";
        Assert.Contains(split, new[] { "dev", "held-out" });
        var allCases = RetrievalEvaluation.LoadCases(split);
        var cases = split == "dev" ? allCases : allCases.Where(item => item.Outcome == "answerable").ToArray();
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        Assert.Equal(CorpusHash, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(fixtures, "classes.json")))));
        var caseSetText = File.ReadAllText(Path.Combine(fixtures, $"evaluation-{split}.json")).ReplaceLineEndings("\n");
        var caseSetHash = split == "dev" ? DevelopmentHash : HeldOutHash;
        Assert.Equal(caseSetHash, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(caseSetText))));
        Assert.Equal(24, allCases.Length);

        using var httpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            BaseAddress = new Uri("http://127.0.0.1:11434"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        var client = new OllamaEmbeddingClient(httpClient, Model);
        Assert.Equal(ModelDigest, await client.GetModelDigestAsync(CancellationToken.None));

        var start = Stopwatch.GetTimestamp();
        var vectors = await client.EmbedAsync(documents.Select(document => document.ToLabeledText()).ToArray(), CancellationToken.None);
        var indexed = documents.Zip(vectors).ToArray();
        var preparation = Stopwatch.GetElapsedTime(start);
        Assert.Equal(9, indexed.Length);

        var diagnostic = new RetrievalCase("diagnostic-shapeshift-paraphrase", "Which class changes form?", "diagnostic", ["classes:7"]);
        var lexical = RetrievalEvaluation.Run(cases.Append(diagnostic), question => LexicalRetriever.Rank(question, documents), hit => hit.Document.SourceId);
        var warmQuery = Assert.Single(await client.EmbedAsync([cases[0].Question], CancellationToken.None));
        var warmDense = EmbeddingRanker.Rank(warmQuery, indexed);
        EmbeddingRanker.Fuse(lexical[0].RankedIds, warmDense.Select(hit => hit.SourceId).ToArray());

        var results = new List<Comparison>(lexical.Length);
        foreach (var keywords in lexical)
        {
            start = Stopwatch.GetTimestamp();
            var queryVectors = await client.EmbedAsync([keywords.Case.Question], CancellationToken.None);
            var embeddingElapsed = Stopwatch.GetElapsedTime(start);
            var query = Assert.Single(queryVectors);
            start = Stopwatch.GetTimestamp();
            var dense = EmbeddingRanker.Rank(query, indexed);
            var denseElapsed = Stopwatch.GetElapsedTime(start);
            var denseIds = dense.Select(hit => hit.SourceId).ToArray();
            start = Stopwatch.GetTimestamp();
            var hybrid = EmbeddingRanker.Fuse(keywords.RankedIds, denseIds);
            var fusionElapsed = Stopwatch.GetElapsedTime(start);
            results.Add(new Comparison(
                keywords,
                new RetrievalRun<RankedSource>(keywords.Case, dense, denseIds, embeddingElapsed + denseElapsed),
                new RetrievalRun<RankedSource>(keywords.Case, hybrid, hybrid.Select(hit => hit.SourceId).ToArray(), keywords.Elapsed + embeddingElapsed + denseElapsed + fusionElapsed),
                embeddingElapsed,
                denseElapsed,
                fusionElapsed));
        }

        output.WriteLine($"Model: {Model} ({ModelDigest}) | Corpus: {CorpusHash} | Dimensions: {vectors[0].Dimensions} | Cutoff: {LexicalRetriever.ResultLimit}");
        output.WriteLine($"Question set: {split} ({caseSetHash})");
        output.WriteLine($"Corpus embedding and preparation: {preparation.TotalMilliseconds:F3} ms");
        foreach (var result in results)
        {
            WriteCase(result);
        }

        var measured = results.Take(cases.Length).ToArray();
        var lexicalRuns = measured.Select(result => result.Lexical).ToArray();
        var denseRuns = measured.Select(result => result.Dense).ToArray();
        var hybridRuns = measured.Select(result => result.Hybrid).ToArray();
        WriteSummary("Lexical", lexicalRuns);
        WriteSummary("Dense", denseRuns);
        WriteSummary("Hybrid", hybridRuns);
        output.WriteLine($"Warm component medians | query embedding {RetrievalEvaluation.MedianMilliseconds(measured.Select(result => result.Embedding)):F3} ms | cosine ranking {RetrievalEvaluation.MedianMilliseconds(measured.Select(result => result.DenseRank)):F3} ms | rank fusion {RetrievalEvaluation.MedianMilliseconds(measured.Select(result => result.Fusion)):F3} ms");
        WriteChanges("Dense", lexicalRuns, denseRuns);
        WriteChanges("Hybrid", lexicalRuns, hybridRuns);
    }

    private void WriteCase(Comparison result)
    {
        var item = result.Lexical.Case;
        output.WriteLine($"{item.Id} [{item.Outcome}] required: {FormatIds(item.RequiredIds)}");
        output.WriteLine($"  Lexical: {FormatIds(result.Lexical.RankedIds)} | {result.Lexical.Elapsed.TotalMilliseconds:F3} ms");
        output.WriteLine($"  Dense: {FormatRanking(result.Dense.Hits)} | query {result.Embedding.TotalMilliseconds:F3} ms | rank {result.DenseRank.TotalMilliseconds:F3} ms");
        output.WriteLine($"  Hybrid: {FormatRanking(result.Hybrid.Hits)} | fusion {result.Fusion.TotalMilliseconds:F3} ms");
    }

    private void WriteSummary<THit>(string name, IReadOnlyList<RetrievalRun<THit>> runs)
    {
        var answerable = runs.Where(run => run.Case.Outcome == "answerable").ToArray();
        var single = answerable.Where(run => run.Case.RequiredIds.Count == 1).ToArray();
        var comparisons = answerable.Where(run => run.Case.RequiredIds.Count > 1).ToArray();
        var ambiguous = runs.Where(run => run.Case.Outcome == "ambiguous").ToArray();
        var unsupported = runs.Where(run => run.Case.Outcome == "unsupported").ToArray();
        output.WriteLine($"{name} summary | top-1 {single.Count(run => run.FirstIsRequired)}/{single.Length} | macro recall@3 {answerable.Average(run => (double)run.MatchedCount / run.Case.RequiredIds.Count):P1} | all-required@3 {answerable.Count(run => run.AllRequired)}/{answerable.Length} | comparisons {comparisons.Count(run => run.AllRequired)}/{comparisons.Length} | median {RetrievalEvaluation.MedianMilliseconds(runs):F3} ms");
        output.WriteLine($"{name} candidate-bearing cases | ambiguous {ambiguous.Count(run => run.RankedIds.Count > 0)}/{ambiguous.Length} | unsupported {unsupported.Count(run => run.RankedIds.Count > 0)}/{unsupported.Length}");
    }

    private void WriteChanges(string name, IReadOnlyList<RetrievalRun<SearchHit>> lexical, IReadOnlyList<RetrievalRun<RankedSource>> candidate)
    {
        var pairs = lexical.Zip(candidate).Where(pair => pair.First.Case.Outcome == "answerable").ToArray();
        var gained = pairs.Where(pair => !pair.First.AllRequired && pair.Second.AllRequired).Select(pair => pair.First.Case.Id);
        var lost = pairs.Where(pair => pair.First.AllRequired && !pair.Second.AllRequired).Select(pair => pair.First.Case.Id);
        var namedLosses = pairs.Where(pair => pair.First.Hits.Any(hit => hit.HasExactTitle
            && pair.First.Case.RequiredIds.Contains(hit.Document.SourceId, StringComparer.Ordinal)
            && !pair.Second.RankedIds.Contains(hit.Document.SourceId, StringComparer.Ordinal))).Select(pair => pair.First.Case.Id);
        output.WriteLine($"{name} changes vs lexical | full coverage gained: {FormatIds(gained)} | full coverage lost: {FormatIds(lost)} | explicit names lost: {FormatIds(namedLosses)}");
    }

    private static string FormatRanking(IEnumerable<RankedSource> hits) =>
        FormatIds(hits.Select(hit => $"{hit.SourceId} ({hit.Score:F4})"));

    private static string FormatIds(IEnumerable<string> ids)
    {
        var text = string.Join(", ", ids);
        return text.Length == 0 ? "none" : text;
    }

    private sealed record Comparison(RetrievalRun<SearchHit> Lexical, RetrievalRun<RankedSource> Dense, RetrievalRun<RankedSource> Hybrid,
        TimeSpan Embedding, TimeSpan DenseRank, TimeSpan Fusion);
}

internal sealed class LiveOllamaFactAttribute : FactAttribute
{
    public LiveOllamaFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WOWIKI_RUN_OLLAMA_EXPERIMENT") != "1")
        {
            Skip = "Set WOWIKI_RUN_OLLAMA_EXPERIMENT=1 to run against a local Ollama instance.";
        }
    }
}
