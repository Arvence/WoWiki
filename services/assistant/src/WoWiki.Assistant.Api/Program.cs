using Microsoft.Extensions.Options;
using WoWiki.Assistant.Api;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<AssistantOptions>()
    .BindConfiguration("Assistant")
    .Validate(options => AssistantOptions.IsBaseAddress(options.ContentBaseUrl), "Assistant:ContentBaseUrl must be an HTTP(S) origin.")
    .Validate(options => AssistantOptions.IsBaseAddress(options.OllamaBaseUrl), "Assistant:OllamaBaseUrl must be an HTTP(S) origin.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.GenerationModel) && !string.IsNullOrWhiteSpace(options.EmbeddingModel), "Assistant model tags are required.")
    .ValidateOnStart();

builder.Services.AddHttpClient(AssistantHttpClients.Content, (services, client) =>
{
    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<AssistantOptions>>().Value.ContentBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
})
    .ConfigurePrimaryHttpMessageHandler(CreateDownstreamHandler)
    .AddTypedClient<ClassContentClient>();
builder.Services.AddHttpClient(AssistantHttpClients.Ollama, (services, client) =>
    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<AssistantOptions>>().Value.OllamaBaseUrl))
    .ConfigurePrimaryHttpMessageHandler(CreateDownstreamHandler);
builder.Services.AddSingleton<AssistantReadiness>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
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
