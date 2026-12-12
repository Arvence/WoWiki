using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using WoWiki.Assistant.Api.Retrieval;

namespace WoWiki.Assistant.Api.Answers;

internal sealed class GroundedAnswerService(ClassContentClient content, OllamaChatClient model, SemaphoreSlim requestGate, ILogger<GroundedAnswerService> logger)
{
    private const int MaximumFieldLength = 256;
    private const string VersionComparisonConnector = @"[^?!.]*\b(?:with|as|and|to|versus|vs\.?)\s+(?:the\s+one\s+)?(?:in\s+)?";
    private static readonly Regex SpecifiedByClue = new(@"\b(?:the|that)\s+class\s+(?:that|which|with)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ProgressionQuestion = new(
        @"\b(?:levels?|level(?:l)?ing|unlock(?:s|ed|ing)?)\b|\bwhen\b.*\b(?:wear\w*|equip\w*|learn\w*)\b|" +
        @"\bwhen\s+(?:can|do(?:es)?)\b.*\b(?:get|gain|acquire)s?\s+(?:(?:an?|the)\s+)?(?:abilit(?:y|ies)|spells?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex IncompleteClassQuestion = new(@"^\s*(?:(?:can|could)\s+you\s+tell\s+me\s+)?(?:what|how)\s+(?:does\s+)?(?:(?:a|an|the)\s+)?(?<title>[\w -]+?)\s+(?<verb>uses?|compares?)\s*[?!.]*\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex UnresolvedVersionReference = new(@"\b(?:in|and|with|compare|versus)\s+(?:that|another|the\s+other)\s+version(?=\s*(?:[?!.]*$|\b(?:as|with|to|from|against|versus)\b))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex RetailVersionComparison = new($@"\b(?:retail\b{VersionComparisonConnector}classic\s+era|classic\s+era\b{VersionComparisonConnector}retail)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal async Task<AssistantReply> AskAsync(string question, string correlationId, CancellationToken cancellationToken)
    {
        if (!requestGate.Wait(0, cancellationToken))
        {
            Log(correlationId, "busy", 0, 0, 0, null, []);
            return AssistantReply.Busy();
        }

        var contentTimer = Stopwatch.StartNew();
        var retrievalTimer = new Stopwatch();
        var modelTimer = new Stopwatch();
        string[] selectedIds = [];
        ModelOutput? result = null;
        var outcome = "cancelled";
        try
        {
            var classes = await content.GetClassesAsync(cancellationToken);
            contentTimer.Stop();
            cancellationToken.ThrowIfCancellationRequested();
            if (classes.Count == 0 || ProgressionQuestion.IsMatch(question) || RetailVersionComparison.IsMatch(question))
            {
                return Track(AssistantReply.InsufficientEvidence());
            }

            if (UnresolvedVersionReference.IsMatch(question))
            {
                return Track(AssistantReply.Clarify("version"));
            }

            var incomplete = IncompleteClassQuestion.Match(question);
            var mentionedClass = incomplete.Groups["title"].Value;
            if (incomplete.Success && classes.Any(record => record.Name.Equals(mentionedClass, StringComparison.OrdinalIgnoreCase)))
            {
                var detail = incomplete.Groups["verb"].Value.StartsWith("compare", StringComparison.OrdinalIgnoreCase) ? "comparison" : "attribute";
                return Track(AssistantReply.Clarify(detail));
            }

            retrievalTimer.Start();
            var ranked = LexicalRetriever.Rank(question, classes.Select(ClassSearchProjection.Create), LexicalRetriever.ResultLimit + 1);
            if (ranked.Count > LexicalRetriever.ResultLimit && ranked[^1].HasExactTitle)
            {
                return Track(AssistantReply.InsufficientEvidence());
            }

            var hits = ranked.Take(LexicalRetriever.ResultLimit).ToArray();
            if (hits.Any(hit => hit.Document.Title.Length > 80 || hit.Document.SourceId.Length > 64))
            {
                return Track(AssistantReply.InsufficientEvidence());
            }

            var records = hits.Select(hit => hit.Document with
            {
                Fields = hit.Document.Fields.Where(field => field.Text.Length <= MaximumFieldLength).ToArray(),
            }).ToArray();
            selectedIds = records.Select(record => record.SourceId).ToArray();
            retrievalTimer.Stop();

            modelTimer.Start();
            result = await model.SelectClaimsAsync(question, records, cancellationToken);
            modelTimer.Stop();
            cancellationToken.ThrowIfCancellationRequested();
            return Track(result is null ? AssistantReply.InsufficientEvidence() : BuildReply(question, result.Selection, hits, records));
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Track(contentTimer.IsRunning ? AssistantReply.ContentUnavailable() : AssistantReply.ModelUnavailable());
        }
        finally
        {
            requestGate.Release();
            Log(correlationId, outcome, contentTimer.Elapsed.TotalMilliseconds, retrievalTimer.Elapsed.TotalMilliseconds, modelTimer.Elapsed.TotalMilliseconds, result, selectedIds);
        }

        AssistantReply Track(AssistantReply reply)
        {
            outcome = reply.Status;
            return reply;
        }
    }

    private static AssistantReply BuildReply(string question, ModelSelection selection, IReadOnlyList<SearchHit> hits, IReadOnlyList<SearchDocument> records)
    {
        if (selection.Status == "needs_clarification")
        {
            return AssistantReply.Clarify(selection.Clarification);
        }

        if (selection.Status == "insufficient_evidence")
        {
            return AssistantReply.InsufficientEvidence();
        }

        var claims = new List<(SearchDocument Source, SearchField Field)>();
        foreach (var claim in selection.Claims.Distinct())
        {
            var source = records.FirstOrDefault(record => record.SourceId == claim?.SourceId);
            var field = source?.Fields.FirstOrDefault(field => field.Name == claim?.Field);
            if (source is null || field is null || field.Text != claim?.Value)
            {
                return AssistantReply.InsufficientEvidence();
            }

            claims.Add((source, field));
        }

        if (hits.Any(hit => hit.HasExactTitle && claims.All(claim => claim.Source.SourceId != hit.Document.SourceId)))
        {
            return AssistantReply.InsufficientEvidence();
        }

        if (HasAmbiguousClassClue(question, hits))
        {
            return AssistantReply.Clarify("class");
        }

        var citedClasses = claims.GroupBy(claim => claim.Source).ToArray();
        var answer = string.Join('\n', citedClasses.Select(group => FormatClass(group.Key.Title, group.Select(claim => claim.Field))));
        var sources = citedClasses.Select(group => new AssistantSource(group.Key.SourceId, group.Key.Title,
            group.Select(claim => claim.Field.Name).ToArray(), $"/database/classes?record={group.Key.SourceId["classes:".Length..]}")).ToArray();
        return new AssistantReply("answered", answer, sources);
    }

    private static bool HasAmbiguousClassClue(string question, IReadOnlyList<SearchHit> hits)
    {
        if (!SpecifiedByClue.IsMatch(question) || hits.Any(hit => hit.HasExactTitle))
        {
            return false;
        }

        var matches = hits.Select(hit => hit.Matches.Where(match => match.Field is "armor" or "resource" or "roles")
            .SelectMany(match => match.Terms.Select(term => (match.Field, term))).ToArray()).ToArray();
        var clueCount = matches.SelectMany(clues => clues).Distinct().Count();
        return clueCount > 0 && matches.Count(clues => clues.Length == clueCount) > 1;
    }

    private static string FormatClass(string name, IEnumerable<SearchField> fields)
    {
        var details = new List<string>();
        string? description = null;
        foreach (var field in fields)
        {
            switch (field.Name)
            {
                case "resource":
                    details.Add($"uses {field.Text}");
                    break;
                case "armor":
                    var armor = field.Text.ToLowerInvariant();
                    details.Add(armor is "cloth" or "leather" or "mail" or "plate" ? $"wears {armor} armor" : $"wears {field.Text}");
                    break;
                case "roles":
                    details.Add(FormatRoles(field));
                    break;
                case "description":
                    description = field.Text;
                    break;
            }
        }

        if (details.Count == 0) return $"{name} — {description}";

        var summary = $"{name} {JoinPhrases(details, "and")}.";
        return description is null ? summary : $"{summary} {description}";
    }

    private static string FormatRoles(SearchField field)
    {
        var roles = field.ExactTerms;
        if (roles is not { Count: > 0 } || roles.Any(role => role is not ("tank" or "healer" or "damage")))
        {
            return $"can fill these roles: {field.Text}";
        }

        var actions = roles.Select(role => role switch
        {
            "healer" => "heal",
            "damage" => "deal damage",
            _ => role,
        }).ToArray();
        return $"can {JoinPhrases(actions, "or")}";
    }

    private static string JoinPhrases(IReadOnlyList<string> phrases, string conjunction) => phrases.Count switch
    {
        1 => phrases[0],
        2 => $"{phrases[0]} {conjunction} {phrases[1]}",
        _ => $"{string.Join(", ", phrases.Take(phrases.Count - 1))}, {conjunction} {phrases[^1]}",
    };

    private void Log(string correlationId, string outcome, double contentMs, double retrievalMs, double modelMs, ModelOutput? result, string[] selectedIds)
    {
        logger.LogInformation("Assistant request {CorrelationId} outcome={Outcome} contentMs={ContentMs:F3} retrievalMs={RetrievalMs:F3} modelMs={ModelMs:F3} loadMs={LoadMs:F3} promptMs={PromptMs:F3} outputMs={OutputMs:F3} promptTokens={PromptTokens} selectedIds={SelectedIds}",
            correlationId, outcome, contentMs, retrievalMs, modelMs, result?.LoadMs, result?.PromptMs, result?.OutputMs, result?.PromptTokens, string.Join(',', selectedIds));
    }
}
