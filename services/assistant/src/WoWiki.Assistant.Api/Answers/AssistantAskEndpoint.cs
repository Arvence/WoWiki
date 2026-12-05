using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace WoWiki.Assistant.Api.Answers;

internal static class AssistantAskEndpoint
{
    private const int BodyLimit = 8_192;
    private const int QuestionLimit = 500;
    private const string CorrelationHeader = "X-Correlation-ID";

    internal static async Task<IResult> HandleAsync(HttpContext context, GroundedAnswerService assistant, CancellationToken cancellationToken)
    {
        var supplied = context.Request.Headers[CorrelationHeader].FirstOrDefault();
        var correlation = (Guid.TryParse(supplied, out var id) ? id : Guid.NewGuid()).ToString("N");
        context.Response.Headers[CorrelationHeader] = correlation;
        context.Response.Headers.CacheControl = "no-store";

        var question = await ReadQuestionAsync(context, cancellationToken);
        var reply = question is null
            ? AssistantReply.InvalidQuestion()
            : await assistant.AskAsync(question, correlation, cancellationToken);
        if (reply.HttpStatusCode == StatusCodes.Status429TooManyRequests)
        {
            context.Response.Headers.RetryAfter = "1";
        }

        return Results.Json(reply, statusCode: reply.HttpStatusCode);
    }

    private static async Task<string?> ReadQuestionAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType() || context.Request.ContentLength > BodyLimit)
        {
            return null;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = BodyLimit;
        }

        try
        {
            var request = await context.Request.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (request.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            using var properties = request.EnumerateObject();
            if (!properties.MoveNext() || !properties.Current.NameEquals("question") || properties.Current.Value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var question = properties.Current.Value.GetString();
            if (properties.MoveNext())
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(question) || question.Length > QuestionLimit ? null : question.Trim();
        }
        catch (Exception exception) when (exception is JsonException or BadHttpRequestException or InvalidOperationException)
        {
            return null;
        }
    }
}
