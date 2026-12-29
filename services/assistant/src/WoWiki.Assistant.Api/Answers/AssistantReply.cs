namespace WoWiki.Assistant.Api.Answers;

internal sealed record AssistantReply(string Status, string Answer, IReadOnlyList<AssistantSource> Sources)
{
    internal static AssistantReply InvalidQuestion() => new("invalid_question", "Enter one question of 1 to 500 characters.", []);
    internal static AssistantReply Busy() => new("busy", "The assistant is busy. Try again shortly.", []);
    internal static AssistantReply Clarify(string detail) => new("needs_clarification", detail switch
    {
        "class" => "Which class do you mean?",
        "dungeon" => "Which Classic Era dungeon do you mean?",
        "faction" => "Are you playing Alliance or Horde? Include your level in the question.",
        "level" => "What level is your character? Include your faction if you know it.",
        "quest" => "Which Classic Era quest do you mean?",
        "item" => "Which Classic Era item do you mean?",
        "preference" => "What matters most to you when choosing a class?",
        "version" => "Which WoW version do you mean?",
        "role" => "What kind of role do you mean?",
        "comparison" => "Which class would you like to compare it with?",
        _ => "Do you mean its resource, armor, roles, or something else?",
    }, []);
    internal static AssistantReply InsufficientEvidence(bool dungeon = false) => new("insufficient_evidence",
        $"I don't have that info in the {(dungeon ? "dungeon" : "class")} records.", []);
    internal static AssistantReply ContentUnavailable() => new("content_unavailable", "WoWiki game data is temporarily unavailable. Try again shortly.", []);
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
