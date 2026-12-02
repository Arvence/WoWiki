using System.Text.Json;
using Microsoft.Extensions.Options;

namespace WoWiki.Assistant.Api;

internal sealed class AssistantReadiness(IHttpClientFactory httpClients, IOptions<AssistantOptions> options)
{
    internal async Task<bool> CheckAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));

        var content = ReadAsync<ContentHealth>(AssistantHttpClients.Content, "/api/health", deadline.Token);
        var ollama = ReadAsync<ModelInventory>(AssistantHttpClients.Ollama, "/api/tags", deadline.Token);
        await Task.WhenAll(content, ollama);
        cancellationToken.ThrowIfCancellationRequested();

        var contentHealth = await content;
        var installedModels = (await ollama)?.Models;
        return contentHealth is { Status: "healthy", Database: "connected" }
            && installedModels?.Any(model => string.Equals(model?.Name, options.Value.GenerationModel, StringComparison.Ordinal)) == true;
    }

    private async Task<T?> ReadAsync<T>(string clientName, string path, CancellationToken cancellationToken) where T : class
    {
        using var client = httpClients.CreateClient(clientName);

        try
        {
            return await client.GetFromJsonAsync<T>(path, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null;
        }
    }

    private sealed record ContentHealth(string? Status, string? Database);
    private sealed record ModelInventory(InstalledModel?[]? Models);
    private sealed record InstalledModel(string? Name);
}
