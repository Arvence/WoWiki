using System.Net;
using System.Text.Json;
using WoWiki.Assistant.Api.Retrieval;

namespace WoWiki.Assistant.Api.Tests.EmbeddingExperiment;

public sealed class EmbeddingExperimentTests
{
    [Fact]
    public void CosineIsOneForIdenticalVectorsAndZeroForOrthogonalVectors()
    {
        var x = EmbeddingVector.Create([2, 0]);

        Assert.Equal(1d, x.CosineSimilarity(EmbeddingVector.Create([4, 0])), precision: 10);
        Assert.Equal(0d, x.CosineSimilarity(EmbeddingVector.Create([0, 3])), precision: 10);
        Assert.Throws<InvalidDataException>(() => x.CosineSimilarity(EmbeddingVector.Create([1])));
    }

    [Fact]
    public void RejectsZeroNonFiniteAndEmptyVectors()
    {
        Assert.Throws<InvalidDataException>(() => EmbeddingVector.Create([0, 0]));
        Assert.Throws<InvalidDataException>(() => EmbeddingVector.Create([float.NaN]));
        Assert.Throws<InvalidDataException>(() => EmbeddingVector.Create([float.PositiveInfinity]));
        Assert.Throws<InvalidDataException>(() => EmbeddingVector.Create([]));
    }

    [Fact]
    public void RanksEveryDocumentByCosineAndBreaksTiesBySourceId()
    {
        var x = EmbeddingVector.Create([1, 0]);
        var y = EmbeddingVector.Create([0, 1]);
        var tied = EmbeddingVector.Create([3, 0]);
        (SearchDocument, EmbeddingVector)[] documents =
        [
            (new("classes:3", "Third", []), x),
            (new("classes:1", "First", []), y),
            (new("classes:2", "Second", []), tied),
        ];

        var hits = EmbeddingRanker.Rank(x, documents);

        Assert.Equal(new[] { "classes:2", "classes:3", "classes:1" }, hits.Select(hit => hit.SourceId));
    }

    [Fact]
    public void FusesOneBasedRanksWithStableTiesAndTheSameCutoff()
    {
        var hits = EmbeddingRanker.Fuse(["classes:2", "classes:1", "classes:4"], ["classes:1", "classes:2", "classes:3"]);

        Assert.Equal(new[] { "classes:1", "classes:2", "classes:3" }, hits.Select(hit => hit.SourceId));
        Assert.Equal(1d / 61 + 1d / 62, hits[0].Score, precision: 12);
        Assert.Equal(1d / 63, hits[2].Score, precision: 12);
    }

    [Theory]
    [InlineData("""{"embeddings":[[1,0]]}""")]
    [InlineData("""{"embeddings":[[1,0],null]}""")]
    [InlineData("""{"embeddings":[[1,0],[1]]}""")]
    [InlineData("""{"embeddings":[[1,0],[0,0]]}""")]
    public async Task RejectsIncompleteOrMalformedBatches(string json)
    {
        using var httpClient = new HttpClient(new EmbeddingHandler(json)) { BaseAddress = new Uri("http://127.0.0.1:11434") };
        var client = new OllamaEmbeddingClient(httpClient, "all-minilm:22m");

        await Assert.ThrowsAsync<InvalidDataException>(() => client.EmbedAsync(["first", "second"], CancellationToken.None));
    }

    [Fact]
    public async Task PreservesBatchOrderAndForbidsTruncation()
    {
        using var httpClient = new HttpClient(new EmbeddingHandler("""{"embeddings":[[1,0],[0,1]]}"""))
        {
            BaseAddress = new Uri("http://127.0.0.1:11434"),
        };
        var client = new OllamaEmbeddingClient(httpClient, "all-minilm:22m");

        var vectors = await client.EmbedAsync(["first", "second"], CancellationToken.None);

        Assert.Equal(2, vectors.Length);
        Assert.Equal(1d, vectors[0].CosineSimilarity(EmbeddingVector.Create([1, 0])), precision: 10);
        Assert.Equal(1d, vectors[1].CosineSimilarity(EmbeddingVector.Create([0, 1])), precision: 10);
    }

    private sealed class EmbeddingHandler(string response) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/embed", request.RequestUri?.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal("all-minilm:22m", body.RootElement.GetProperty("model").GetString());
            Assert.False(body.RootElement.GetProperty("truncate").GetBoolean());
            Assert.Equal(new[] { "first", "second" }, body.RootElement.GetProperty("input").EnumerateArray().Select(value => value.GetString()));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }
    }
}
