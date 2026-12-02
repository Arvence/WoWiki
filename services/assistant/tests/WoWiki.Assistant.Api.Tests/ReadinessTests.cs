using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace WoWiki.Assistant.Api.Tests;

public sealed class ReadinessTests
{
    [Theory]
    [InlineData("connected", true, HttpStatusCode.OK, "ready")]
    [InlineData("connected", false, HttpStatusCode.ServiceUnavailable, "unavailable")]
    [InlineData("unavailable", true, HttpStatusCode.ServiceUnavailable, "unavailable")]
    public async Task RequiresHealthyContentAndTheConfiguredGenerationModel(string database, bool modelInstalled, HttpStatusCode expectedStatus, string expectedBody)
    {
        using var factory = CreateFactory((_, _) => Task.FromResult(ModelInventory(modelInstalled)), database);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/assistant/ready");

        Assert.Equal(expectedStatus, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal(expectedBody, Assert.Single(body!).Value);
    }

    [Fact]
    public async Task TimesOutAnUnresponsiveRuntimeAndKeepsLivenessAvailable()
    {
        using var factory = CreateFactory(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Expected the readiness probe to cancel the request.");
        });
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(8);

        using var response = await client.GetAsync("/api/assistant/ready");
        using var liveness = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }

    [Fact]
    public async Task RecoversOnTheNextReadinessRequestAfterARuntimeFailure()
    {
        var available = false;
        using var factory = CreateFactory((_, _) => Task.FromResult(available
            ? ModelInventory(true)
            : new HttpResponseMessage(HttpStatusCode.BadGateway)));
        using var client = factory.CreateClient();

        using var unavailableResponse = await client.GetAsync("/api/assistant/ready");
        available = true;
        using var readyResponse = await client.GetAsync("/api/assistant/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailableResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
    }

    [Theory]
    [InlineData("file:///tmp")]
    [InlineData("http://user:password@example.invalid/")]
    [InlineData("http://localhost:5000/custom")]
    public void RejectsInvalidConfiguredOriginsAtStartup(string address)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Assistant:ContentBaseUrl", address);
            builder.ConfigureLogging(logging => logging.ClearProviders());
        });

        var error = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("Assistant:ContentBaseUrl", error.Message);
    }

    private static WebApplicationFactory<Program> CreateFactory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> ollama, string database = "connected")
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Assistant:GenerationModel", "generator:test");
            builder.ConfigureServices(services =>
            {
                services.AddHttpClient(AssistantHttpClients.Content).ConfigurePrimaryHttpMessageHandler(() => new TestHandler((request, _) =>
                {
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.Equal("/api/health", request.RequestUri?.AbsolutePath);
                    return Task.FromResult(JsonResponse(new { status = "healthy", database }));
                }));
                services.AddHttpClient(AssistantHttpClients.Ollama).ConfigurePrimaryHttpMessageHandler(() => new TestHandler((request, cancellationToken) =>
                {
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.Equal("/api/tags", request.RequestUri?.AbsolutePath);
                    return ollama(request, cancellationToken);
                }));
            });
        });
    }

    private static HttpResponseMessage ModelInventory(bool installed) =>
        JsonResponse(new { models = new[] { new { name = installed ? "generator:test" : "generator:other-tag" } } });

    private static HttpResponseMessage JsonResponse(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
