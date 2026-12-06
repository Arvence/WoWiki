using System.Net.Http.Json;

namespace WoWiki.Assistant.Api.Tests.EmbeddingExperiment;

internal sealed class OllamaEmbeddingClient(HttpClient httpClient, string model)
{
    internal async Task<string> GetModelDigestAsync(CancellationToken cancellationToken)
    {
        var tags = await httpClient.GetFromJsonAsync<ModelTags>("/api/tags", cancellationToken);
        var digest = tags?.Models?.SingleOrDefault(tag => tag.Name == model)?.Digest;
        return digest ?? throw new InvalidDataException($"Ollama does not have model {model} installed.");
    }

    internal async Task<EmbeddingVector[]> EmbedAsync(IReadOnlyList<string> input, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("/api/embed", new { model, input, truncate = false }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<EmbedResponse>(cancellationToken);
        if (payload?.Embeddings is not { } embeddings || embeddings.Length != input.Count)
        {
            throw new InvalidDataException("Ollama must return one embedding per input.");
        }

        var vectors = embeddings.Select(vector => EmbeddingVector.Create(vector
            ?? throw new InvalidDataException("Ollama returned a missing embedding."))).ToArray();
        if (vectors.Length > 0 && vectors.Any(vector => vector.Dimensions != vectors[0].Dimensions))
        {
            throw new InvalidDataException("Ollama returned embeddings with inconsistent dimensions.");
        }

        return vectors;
    }

    private sealed record ModelTags(ModelTag[]? Models);
    private sealed record ModelTag(string Name, string Digest);
    private sealed record EmbedResponse(float[]?[]? Embeddings);
}
