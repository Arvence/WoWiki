using Microsoft.Extensions.Options;
using WoWiki.Assistant.Api;
using WoWiki.Assistant.Api.Answers;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

builder.Services.AddOptions<AssistantOptions>()
    .BindConfiguration("Assistant")
    .Validate(options => AssistantOptions.IsBaseAddress(options.ContentBaseUrl), "Assistant:ContentBaseUrl must be an HTTP(S) origin.")
    .Validate(options => AssistantOptions.IsBaseAddress(options.OllamaBaseUrl), "Assistant:OllamaBaseUrl must be an HTTP(S) origin.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.GenerationModel), "Assistant:GenerationModel is required.")
    .ValidateOnStart();

builder.Services.AddHttpClient(AssistantHttpClients.Content, (services, client) =>
{
    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<AssistantOptions>>().Value.ContentBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(3);
})
    .ConfigurePrimaryHttpMessageHandler(CreateDownstreamHandler)
    .AddTypedClient<GameContentClient>();
builder.Services.AddHttpClient(AssistantHttpClients.Ollama, (services, client) =>
{
    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<AssistantOptions>>().Value.OllamaBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(60);
    client.MaxResponseContentBufferSize = 64 * 1024;
})
    .ConfigurePrimaryHttpMessageHandler(CreateDownstreamHandler)
    .AddTypedClient<OllamaChatClient>();
builder.Services.AddSingleton<AssistantReadiness>();
builder.Services.AddSingleton(_ => new SemaphoreSlim(1, 1));
builder.Services.AddScoped<GroundedAnswerService>();
builder.Services.AddScoped<AdventureAnswerService>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapPost("/api/assistant/ask", AssistantAskEndpoint.HandleAsync);
app.MapGet("/api/assistant/ready", async (AssistantReadiness readiness, CancellationToken cancellationToken) =>
{
    var isReady = await readiness.CheckAsync(cancellationToken);
    return isReady
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.Run();

static HttpClientHandler CreateDownstreamHandler() => new()
{
    AllowAutoRedirect = false,
    UseCookies = false,
    UseProxy = false,
};

public partial class Program;
