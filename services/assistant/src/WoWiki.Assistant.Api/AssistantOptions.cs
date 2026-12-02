namespace WoWiki.Assistant.Api;

internal sealed class AssistantOptions
{
    public string ContentBaseUrl { get; set; } = string.Empty;
    public string OllamaBaseUrl { get; set; } = string.Empty;
    public string GenerationModel { get; set; } = string.Empty;
    public string EmbeddingModel { get; set; } = string.Empty;

    internal static bool IsBaseAddress(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme is "http" or "https")
        && uri.Host.Length > 0
        && uri.UserInfo.Length == 0
        && uri.AbsolutePath == "/"
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0;
}
