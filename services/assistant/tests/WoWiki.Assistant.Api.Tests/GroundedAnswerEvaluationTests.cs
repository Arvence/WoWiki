using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WoWiki.Assistant.Api.Answers;
using WoWiki.Assistant.Api.Retrieval;
using Xunit.Abstractions;

namespace WoWiki.Assistant.Api.Tests;

public sealed class GroundedAnswerEvaluationTests(ITestOutputHelper output)
{
    [LiveGroundedAnswerFact]
    public async Task ScoresTheSelectedSetAgainstTheLiveAskEndpoint()
    {
        using var client = CreateClient(EvaluationOrigin());
        var split = Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_SPLIT") ?? "dev";
        Assert.Contains(split, new[] { "dev", "held-out", "uncertainty" });
        var runs = int.Parse(Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_RUNS") ?? (split == "dev" ? "2" : "1"));
        var limit = int.Parse(Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_LIMIT") ?? "3");
        Assert.InRange(runs, 1, 5);
        Assert.InRange(limit, 2, 3);
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "fixtures", $"evaluation-{split}.json");
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(fixturePath));
        var documents = RetrievalEvaluation.LoadDocuments().ToDictionary(document => document.SourceId);
        var live = await client.GetFromJsonAsync<ClassRecord[]>("/api/classes");
        Assert.NotNull(live);
        Assert.Equal(documents.Values.Select(document => document.ToLabeledText()).Order(), live.Select(ClassSearchProjection.Create).Select(document => document.ToLabeledText()).Order());
        var firstRun = new Dictionary<string, string>();
        var changed = new List<string>();
        var mismatches = new List<string>();
        var gateFailures = new List<string>();
        var allLatencies = new List<TimeSpan>();

        foreach (var run in Enumerable.Range(1, runs))
        {
            var latencies = new List<TimeSpan>();
            var correctOutcomes = 0;
            var retrievalCoverage = 0;
            var correctAnswers = 0;
            var correctClarifications = 0;
            var correctAbstentions = 0;
            var supportedLines = 0;
            var emittedLines = 0;
            var invalidLinks = 0;
            var errors = 0;
            foreach (var family in fixture.RootElement.EnumerateArray())
            {
                var expectedStatus = family.GetProperty("outcome").GetString() switch
                {
                    "answerable" => "answered",
                    "ambiguous" => "needs_clarification",
                    _ => "insufficient_evidence",
                };
                var expectedClarifications = family.TryGetProperty("clarificationReasons", out var reasons)
                    ? reasons.EnumerateArray().Select(reason => AssistantReply.Clarify(reason.GetString()!).Answer).ToArray()
                    : [];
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
                    if (expectedStatus == "answered")
                    {
                        var retrieved = LexicalRetriever.Rank(question, documents.Values, limit).Select(hit => hit.Document.SourceId).ToHashSet();
                        var missing = expectedEvidence.Select(evidence => evidence.Id).Distinct().Where(sourceId => !retrieved.Contains(sourceId)).ToArray();
                        retrievalCoverage += missing.Length == 0 ? 1 : 0;
                        if (missing.Length > 0) output.WriteLine($"Run {run} {id} retrieval missed {string.Join(',', missing)}");
                    }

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
                        errors++;
                        mismatches.Add($"Run {run} {id}: HTTP {(int)response.StatusCode}");
                        continue;
                    }

                    var reply = JsonSerializer.Deserialize<AssistantReply>(raw, JsonSerializerOptions.Web)!;
                    var correctStatus = reply.Status == expectedStatus;
                    correctOutcomes += correctStatus ? 1 : 0;
                    var actualEvidence = reply.Sources.SelectMany(source => source.Fields.Select(field => (source.Id, Field: field))).ToArray();
                    var expectedFields = expectedEvidence.Select(evidence => (evidence.Id, evidence.Field)).ToHashSet();
                    var expectedSources = expectedFields.SetEquals(actualEvidence) && actualEvidence.Length == expectedFields.Count;
                    var answerLines = reply.Status == "answered" ? reply.Answer.Split('\n') : [];
                    var supported = answerLines.Count(line => reply.Sources.Any(source =>
                        documents.TryGetValue(source.Id, out var document) && source.Fields.Count > 0
                        && source.Fields.All(name => document.Fields.Any(field => field.Name == name && ContainsFact(line, document.Title, name, field.Text)))));
                    var requiredFacts = expectedEvidence.All(evidence => answerLines.Any(line => ContainsFact(line, documents[evidence.Id].Title, evidence.Field, evidence.Value)));
                    var links = reply.Sources.All(source => documents.TryGetValue(source.Id, out var document)
                        && source.Title == document.Title && source.Href == $"/database/classes?record={source.Id["classes:".Length..]}");
                    invalidLinks += links ? 0 : 1;
                    supportedLines += supported;
                    emittedLines += answerLines.Length;
                    var expectedLines = expectedEvidence.Select(evidence => evidence.Id).Distinct().Count();
                    var clarificationMatches = expectedClarifications.Length == 0 || expectedClarifications.Contains(reply.Answer);
                    var correctContent = expectedSources && requiredFacts && answerLines.Length == expectedLines && supported == answerLines.Length && links && clarificationMatches;
                    correctAnswers += correctStatus && correctContent && expectedStatus == "answered" ? 1 : 0;
                    correctClarifications += correctStatus && correctContent && expectedStatus == "needs_clarification" ? 1 : 0;
                    correctAbstentions += correctStatus && correctContent && expectedStatus == "insufficient_evidence" ? 1 : 0;
                    if (!correctStatus || !correctContent)
                    {
                        mismatches.Add($"Run {run} {id}: expected {expectedStatus}, got {reply.Status}, required facts={requiredFacts}, exact fields={expectedSources}, citation support={supported}/{answerLines.Length}, canonical links={links}, clarification fits={clarificationMatches}");
                    }
                }
            }

            Assert.Equal(24, latencies.Count);
            allLatencies.AddRange(latencies);
            output.WriteLine($"Run {run} summary: retrieval {retrievalCoverage}/12 | answers {correctAnswers}/12 | clarification {correctClarifications}/6 | abstention {correctAbstentions}/6 | status {correctOutcomes}/24 | citation support {supportedLines}/{emittedLines} | invalid links {invalidLinks} | HTTP errors {errors} | {Latency(latencies)}");
            var missedQualityThreshold = correctAnswers < 10 || correctClarifications < 5 || correctAbstentions < 6
                || supportedLines != emittedLines || invalidLinks > 0 || errors > 0;
            var missedReleaseThreshold = split == "held-out" && (retrievalCoverage < 11 || Percentile95(latencies) > 20_000);
            if (split != "dev" && (missedQualityThreshold || missedReleaseThreshold))
            {
                gateFailures.Add($"Run {run} missed an acceptance threshold for {split}. See the summary and individual responses.");
            }
        }

        output.WriteLine($"All runs: {Latency(allLatencies)} | changed public outputs: {string.Join(", ", changed.DefaultIfEmpty("none"))}");
        foreach (var mismatch in mismatches) output.WriteLine(mismatch);
        var failures = split == "dev" ? mismatches : gateFailures;
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [LiveGroundedAnswerFact]
    public async Task MeasuresAColdRequestAndVerifiesConcurrentRecovery()
    {
        using var client = CreateClient(EvaluationOrigin());
        var question = new { question = "What resource does Warrior use?" };
        var start = Stopwatch.GetTimestamp();
        using var cold = await client.PostAsJsonAsync("/api/assistant/ask", question);
        output.WriteLine($"Cold HTTP {(int)cold.StatusCode} | {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms | correlation={cold.Headers.GetValues("X-Correlation-ID").Single()}");
        var coldReply = await cold.Content.ReadFromJsonAsync<AssistantReply>();
        Assert.Contains(coldReply!.Status, new[] { "answered", "model_unavailable" });
        using var warm = await client.PostAsJsonAsync("/api/assistant/ask", question);
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        var started = client.PostAsJsonAsync("/api/assistant/ask", question);
        var concurrent = client.PostAsJsonAsync("/api/assistant/ask", question);
        using var first = await started;
        using var second = await concurrent;
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.TooManyRequests }, new[] { first.StatusCode, second.StatusCode }.Order());
        Assert.NotNull((first.StatusCode == HttpStatusCode.TooManyRequests ? first : second).Headers.RetryAfter);
        using var retry = await client.PostAsJsonAsync("/api/assistant/ask", question);
        Assert.Equal("answered", (await retry.Content.ReadFromJsonAsync<AssistantReply>())?.Status);
        output.WriteLine("Two concurrent requests returned 200 and 429; a manual retry returned a sourced answer.");
    }

    [LiveGroundedAnswerFact]
    public async Task DiagnosesTheShapeshiftParaphraseWithOracleContext()
    {
        const string question = "Which class changes form?";
        var documents = RetrievalEvaluation.LoadDocuments();
        using var gateway = CreateClient(EvaluationOrigin());
        using var normal = await gateway.PostAsJsonAsync("/api/assistant/ask", new { question });
        var normalReply = await normal.Content.ReadFromJsonAsync<AssistantReply>();
        var ranked = LexicalRetriever.Rank(question, documents);
        Assert.DoesNotContain(ranked, hit => hit.Document.SourceId == "classes:7");
        Assert.NotEqual("answered", normalReply?.Status);

        var druid = documents.Single(document => document.SourceId == "classes:7");
        using var ollama = CreateClient("http://127.0.0.1:11434");
        var model = new OllamaChatClient(ollama, Options.Create(new AssistantOptions { GenerationModel = "qwen2.5:7b-instruct-q4_K_M" }));
        var oracle = await model.SelectClaimsAsync(question, [druid], CancellationToken.None);
        var claim = Assert.Single(oracle!.Selection.Claims);
        var description = druid.Fields.Single(field => field.Name == "description");
        Assert.Equal(new ModelClaim(druid.SourceId, description.Name, description.Text), claim);
        output.WriteLine($"Normal retrieval [{string.Join(',', ranked.Select(hit => hit.Document.SourceId))}] returned {normalReply?.Status}. With {druid.SourceId} supplied, the model selected {claim}.");
    }

    private static bool ContainsFact(string line, string title, string field, string value)
    {
        var phrase = field switch
        {
            "resource" => $"uses {value}",
            "armor" => $"wears {value.ToLowerInvariant()} armor",
            "roles" => ExpectedRoles(value),
            _ => value,
        };
        return line.StartsWith(title + " ", StringComparison.Ordinal) && line.Contains(phrase, StringComparison.Ordinal);
    }

    private static string ExpectedRoles(string value)
    {
        var roles = value.Split(", ").Select(role => role switch
        {
            "tank" => "tank",
            "healer" => "heal",
            "damage" => "deal damage",
            _ => null,
        }).ToArray();
        if (roles.Contains(null)) return $"can fill these roles: {value}";
        if (roles.Length == 1) return $"can {roles[0]}";

        var separator = roles.Length == 2 ? " or " : ", or ";
        return $"can {string.Join(", ", roles[..^1])}{separator}{roles[^1]}";
    }

    private static double Percentile95(List<TimeSpan> times) => times.Order().ElementAt((int)Math.Ceiling(times.Count * 0.95) - 1).TotalMilliseconds;

    private static string Latency(List<TimeSpan> times) => $"n={times.Count}, p50 {RetrievalEvaluation.MedianMilliseconds(times):F0} ms, p95 {Percentile95(times):F0} ms";

    private static string EvaluationOrigin() => Environment.GetEnvironmentVariable("WOWIKI_ASSISTANT_EVAL_ORIGIN")!;

    private static HttpClient CreateClient(string origin)
    {
        Assert.True(Uri.TryCreate(origin, UriKind.Absolute, out var address) && address.IsLoopback);
        return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            BaseAddress = address,
            Timeout = TimeSpan.FromSeconds(75),
        };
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
