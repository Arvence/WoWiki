namespace WoWiki.Assistant.Api.Answers;

internal sealed record AssistantReply(string Status, string Answer, IReadOnlyList<AssistantSource> Sources)
{
    internal static AssistantReply InvalidQuestion() => new("invalid_question", "Enter one question of 1 to 500 characters.", []);
    internal static AssistantReply Busy() => new("busy", "The assistant is busy. Try again shortly.", []);
    internal static AssistantReply Clarify(string detail) => new("needs_clarification", detail switch
    {
        "class" => "Which WoWiki class or classes do you mean?",
        "preference" => "What matters most to you when choosing a class?",
        _ => "Which class detail would you like to look up?",
    }, []);
    internal static AssistantReply InsufficientEvidence() => new("insufficient_evidence", "The available WoWiki class records do not contain enough information to answer.", []);
    internal static AssistantReply ContentUnavailable() => new("content_unavailable", "WoWiki class data is temporarily unavailable. Try again shortly.", []);
    internal static AssistantReply ModelUnavailable() => new("model_unavailable", "The assistant is temporarily unable to generate a reply. Try again shortly.", []);

    internal int HttpStatusCode => Status switch
    {
        "invalid_question" => StatusCodes.Status400BadRequest,
        "busy" => StatusCodes.Status429TooManyRequests,
        "content_unavailable" or "model_unavailable" => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status200OK,
    };
}

internal sealed record AssistantSource(string Id, string Title, IReadOnlyList<string> Fields, string Href);
