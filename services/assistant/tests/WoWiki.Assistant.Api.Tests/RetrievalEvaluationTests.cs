using WoWiki.Assistant.Api.Retrieval;
using Xunit.Abstractions;

namespace WoWiki.Assistant.Api.Tests;

public sealed class RetrievalEvaluationTests(ITestOutputHelper output)
{
    [Fact]
    public void ReportsDevelopmentBaseline()
    {
        var documents = RetrievalEvaluation.LoadDocuments();
        var cases = RetrievalEvaluation.LoadDevelopmentCases();
        var runs = RetrievalEvaluation.Run(cases, Rank, SourceId);
        var answerable = runs.Where(run => run.Case.Outcome == "answerable").ToArray();
        var singleTarget = answerable.Where(run => run.Case.RequiredIds.Count == 1).ToArray();
        var comparisons = answerable.Where(run => run.Case.RequiredIds.Count > 1).ToArray();

        Assert.Equal(9, documents.Length);
        Assert.Equal(24, runs.Length);
        Assert.Equal(12, answerable.Length);
        Assert.Equal(6, singleTarget.Length);
        Assert.Equal(6, comparisons.Length);
        Assert.All(runs, run => Assert.True(run.Hits.Count <= LexicalRetriever.ResultLimit));

        foreach (var run in runs)
        {
            WriteTrace(run);
        }

        foreach (var run in runs.Where(run => run.Case.Id is "dev-01-en" or "dev-02-en"))
        {
            output.WriteLine($"{run.Case.Id} labeled evidence documents");
            foreach (var hit in run.Hits.Where(hit => run.Case.RequiredIds.Contains(hit.Document.SourceId, StringComparer.Ordinal)))
            {
                output.WriteLine(hit.Document.ToLabeledText());
            }
        }

        output.WriteLine($"Single-target top-1: {singleTarget.Count(run => run.FirstIsRequired)}/{singleTarget.Length}");
        output.WriteLine($"Macro recall@3: {answerable.Average(run => (double)run.MatchedCount / run.Case.RequiredIds.Count):P1}");
        output.WriteLine($"All required@3: {answerable.Count(run => run.AllRequired)}/{answerable.Length}");
        output.WriteLine($"Comparison all required@3: {comparisons.Count(run => run.AllRequired)}/{comparisons.Length}");
        output.WriteLine($"Median warm ranking time: {RetrievalEvaluation.MedianMilliseconds(runs):F3} ms ({runs.Length} cases)");

        var diagnostic = new RetrievalCase("diagnostic-shapeshift-paraphrase", "Which class changes form?", "diagnostic", ["classes:7"]);
        WriteTrace(Assert.Single(RetrievalEvaluation.Run([diagnostic], Rank, SourceId)));

        IReadOnlyList<SearchHit> Rank(string question) => LexicalRetriever.Rank(question, documents);
    }

    private static string SourceId(SearchHit hit) => hit.Document.SourceId;

    private void WriteTrace(RetrievalRun<SearchHit> run)
    {
        var ranked = run.Hits.Select(hit =>
        {
            var evidence = hit.Matches.Select(match => $"{match.Field}=[{string.Join(", ", match.Terms)}] +{match.Score}");
            return $"{hit.Document.SourceId} ({hit.Score}: {string.Join("; ", evidence)})";
        }).ToArray();
        var expected = run.Case.RequiredIds.Count == 0 ? "none" : string.Join(", ", run.Case.RequiredIds);
        var matches = ranked.Length == 0 ? "none" : string.Join(" | ", ranked);
        output.WriteLine($"{run.Case.Id} [{run.Case.Outcome}] {run.Case.Question}");
        output.WriteLine($"  Expected: {expected} | Retrieved: {matches} | {run.Elapsed.TotalMilliseconds:F3} ms");
    }
}
