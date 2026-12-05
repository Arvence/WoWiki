using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WoWiki.Assistant.Api.Answers;
using Xunit.Abstractions;

namespace WoWiki.Assistant.Api.Tests;

public sealed class GroundedAnswerEvaluationTests(ITestOutputHelper output)
{
    [LiveGroundedAnswerFact]
    public async Task ScoresTwoRunsOfTheDevelopmentSetAgainstTheLiveAskEndpoint()
    {
        var origin = Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_ORIGIN");
        Assert.True(Uri.TryCreate(origin, UriKind.Absolute, out var address) && address.IsLoopback);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            BaseAddress = address,
            Timeout = TimeSpan.FromSeconds(75),
        };
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "evaluation-dev.json");
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(fixturePath));
        var documents = RetrievalEvaluation.LoadDocuments().ToDictionary(document => document.SourceId);
        var firstRun = new Dictionary<string, string>();
        var changed = new List<string>();
        var mismatches = new List<string>();

        foreach (var run in new[] { 1, 2 })
        {
            var latencies = new List<TimeSpan>();
            var correctOutcomes = 0;
            var supportedSentences = 0;
            var emittedSentences = 0;
            foreach (var family in fixture.RootElement.EnumerateArray())
            {
                var expectedStatus = family.GetProperty("outcome").GetString() switch
                {
                    "answerable" => "answered",
                    "ambiguous" => "needs_clarification",
                    _ => "insufficient_evidence",
                };
                var expectedEvidence = family.GetProperty("evidence").EnumerateArray().Select(evidence =>
                {
                    var value = evidence.GetProperty("value");
                    return (Id: evidence.GetProperty("sourceId").GetString()!, Field: evidence.GetProperty("field").GetString()!,
                        Value: value.ValueKind == JsonValueKind.Array ? string.Join(", ", value.EnumerateArray().Select(item => item.GetString())) : value.GetString()!);
                }).ToArray();
                foreach (var test in family.GetProperty("cases").EnumerateArray())
                {
                    var id = test.GetProperty("id").GetString()!;
                    var question = test.GetProperty("question").GetString()!;
                    var start = Stopwatch.GetTimestamp();
                    using var response = await client.PostAsJsonAsync("/api/assistant/ask", new { question });
                    var raw = await response.Content.ReadAsStringAsync();
                    var elapsed = Stopwatch.GetElapsedTime(start);
                    latencies.Add(elapsed);
                    var correlation = response.Headers.TryGetValues("X-Correlation-ID", out var ids) ? ids.Single() : "missing";
                    output.WriteLine($"Run {run} {id} expected={expectedStatus} HTTP={(int)response.StatusCode} elapsedMs={elapsed.TotalMilliseconds:F0} correlation={correlation} {raw}");
                    if (run == 1)
                    {
                        firstRun.Add(id, raw);
                    }
                    else if (raw != firstRun[id])
                    {
                        changed.Add(id);
                    }

                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        mismatches.Add($"Run {run} {id}: HTTP {(int)response.StatusCode}");
                        continue;
                    }

                    var reply = JsonSerializer.Deserialize<AssistantReply>(raw, JsonSerializerOptions.Web)!;
                    var correctStatus = reply.Status == expectedStatus;
                    correctOutcomes += correctStatus ? 1 : 0;
                    var actualEvidence = reply.Sources.SelectMany(source => source.Fields.Select(field => (source.Id, Field: field))).ToArray();
                    var expectedFields = expectedEvidence.Select(evidence => (evidence.Id, evidence.Field)).ToHashSet();
                    var expectedSources = expectedFields.SetEquals(actualEvidence) && actualEvidence.Length == expectedFields.Count;
                    var actualSentences = reply.Status == "answered" ? reply.Answer.Split('\n') : [];
                    var supported = actualSentences.Count(sentence => expectedEvidence.Any(evidence =>
                        sentence.StartsWith(documents[evidence.Id].Title + " ", StringComparison.Ordinal)
                        && sentence.Contains(evidence.Value, StringComparison.Ordinal)));
                    supportedSentences += supported;
                    emittedSentences += actualSentences.Length;
                    if (!correctStatus || !expectedSources || supported != expectedFields.Count || supported != actualSentences.Length)
                    {
                        mismatches.Add($"Run {run} {id}: expected {expectedStatus}, got {reply.Status}, matching evidence={expectedSources}, sentence support={supported}/{actualSentences.Length}");
                    }
                }
            }

            output.WriteLine($"Run {run}: status {correctOutcomes}/{latencies.Count} | supported sentences {supportedSentences}/{emittedSentences} | median {RetrievalEvaluation.MedianMilliseconds(latencies):F0} ms");
        }

        output.WriteLine($"Changed public outputs between runs: {string.Join(", ", changed.DefaultIfEmpty("none"))}");
        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }
}

internal sealed class LiveGroundedAnswerFactAttribute : FactAttribute
{
    public LiveGroundedAnswerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_ORIGIN")))
        {
            Skip = "Set WOWIKI_ASSISTANT_EVAL_ORIGIN to the loopback gateway origin with NestJS and Ollama running.";
        }
    }
}
