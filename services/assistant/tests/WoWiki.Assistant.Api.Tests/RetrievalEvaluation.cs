using System.Diagnostics;
using System.Text.Json;
using WoWiki.Assistant.Api.Retrieval;

namespace WoWiki.Assistant.Api.Tests;

internal static class RetrievalEvaluation
{
    internal static SearchDocument[] LoadDocuments()
    {
        var json = File.ReadAllBytes(FixturePath("classes.json"));
        var records = JsonSerializer.Deserialize<ClassRecord[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Missing class records.");
        return records.Select(ClassSearchProjection.Create).ToArray();
    }

    internal static RetrievalCase[] LoadDevelopmentCases() => LoadCases("dev");

    internal static RetrievalCase[] LoadCases(string split)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(FixturePath($"evaluation-{split}.json")));
        return json.RootElement.EnumerateArray().SelectMany(family =>
        {
            var requiredIds = family.GetProperty("requiredSourceIds").EnumerateArray().Select(value => value.GetString()!).ToArray();
            var outcome = family.GetProperty("outcome").GetString()!;
            return family.GetProperty("cases").EnumerateArray().Select(item =>
                new RetrievalCase(item.GetProperty("id").GetString()!, item.GetProperty("question").GetString()!, outcome, requiredIds));
        }).ToArray();
    }

    internal static RetrievalRun<THit>[] Run<THit>(IEnumerable<RetrievalCase> cases, Func<string, IReadOnlyList<THit>> rank, Func<THit, string> sourceId)
    {
        var inputs = cases.ToArray();
        foreach (var input in inputs)
        {
            rank(input.Question);
        }

        return inputs.Select(input =>
        {
            var start = Stopwatch.GetTimestamp();
            var hits = rank(input.Question);
            var elapsed = Stopwatch.GetElapsedTime(start);
            return new RetrievalRun<THit>(input, hits, hits.Select(sourceId).ToArray(), elapsed);
        }).ToArray();
    }

    internal static double MedianMilliseconds<THit>(IEnumerable<RetrievalRun<THit>> runs) =>
        MedianMilliseconds(runs.Select(run => run.Elapsed));

    internal static double MedianMilliseconds(IEnumerable<TimeSpan> times)
    {
        var samples = times.Select(time => time.TotalMilliseconds).Order().ToArray();
        return (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) / 2;
    }

    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
}

internal sealed record RetrievalCase(string Id, string Question, string Outcome, IReadOnlyList<string> RequiredIds);

internal sealed record RetrievalRun<THit>(RetrievalCase Case, IReadOnlyList<THit> Hits, IReadOnlyList<string> RankedIds, TimeSpan Elapsed)
{
    internal int MatchedCount => RankedIds.Intersect(Case.RequiredIds, StringComparer.Ordinal).Count();
    internal bool FirstIsRequired => RankedIds.Count > 0 && Case.RequiredIds.Contains(RankedIds[0], StringComparer.Ordinal);
    internal bool AllRequired => MatchedCount == Case.RequiredIds.Count;
}
