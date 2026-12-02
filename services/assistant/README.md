# WoWiki Assistant

WoWiki Assistant is a local AI project for players browsing the WoWiki game database. The first release will help players look up and compare Classic classes, with English as the primary language and Turkish also supported. Answers will link to the supporting WoWiki records so players can verify the details. When the available records leave a question unanswered, the assistant will say what information is missing.

## How it will work

1. A player submits a question from WoWiki. YARP routes the request to the optional .NET 10 assistant service.
2. The assistant finds relevant records from WoWiki's public NestJS content API. BGE-M3 is the candidate for matching English and Turkish questions to the available records by meaning.
3. Ollama runs Qwen locally. Qwen uses the retrieved records to write an answer, and the assistant returns it with links to its sources.

The current implementation provides the local runtime, health checks and a client that reads the public Classic Era class records. The assistant API listens on `127.0.0.1:5300`, and YARP exposes its readiness endpoint through WoWiki at `http://localhost:8080`.

The [class corpus and evaluation](tests/fixtures/README.md) explains how the public records were captured and how the English and Turkish cases will be graded.

## Start locally

Start the usual WoWiki services from the repository root with `npm run start:all`. In another terminal, start Ollama from `services/assistant`:

```powershell
docker info --format '{{.OSType}}'
docker compose config --quiet
docker compose up -d
docker compose exec -T ollama ollama pull qwen2.5:7b-instruct-q4_K_M
docker compose exec -T ollama ollama pull bge-m3:567m
docker compose exec -T ollama ollama list
dotnet run --project src/WoWiki.Assistant.Api
```

Docker Desktop must be running with the Linux engine selected. The first download includes the Ollama image and both models. The Compose service runs on CPU by default, publishes port 11434 on IPv4 loopback and stores the weights in the `ollama-models` volume.

The initial setup used Ollama `0.40.14` with image digest `sha256:ebaef4f4c5d93660e1f25f8ad085a112f51ccfb0e8458073e71793959dba91c9`.

On Docker Desktop for Windows with the WSL2 backend and a supported NVIDIA GPU, start the same service with the GPU overlay. Keep the base Compose command for CPU mode.

```powershell
docker compose -f compose.yaml -f compose.gpu.yaml up -d
```

The appsettings defaults point at the standard local ports. Override them when running an isolated instance. For example, set `Assistant__ContentBaseUrl` or `Assistant__OllamaBaseUrl` to an HTTP(S) origin and `Assistant__GenerationModel` or `Assistant__EmbeddingModel` to the corresponding installed tag.

## Check the setup

Run these checks in a separate terminal:

```powershell
Invoke-RestMethod http://127.0.0.1:5300/health
Invoke-RestMethod http://localhost:8080/api/assistant/ready
Invoke-RestMethod http://localhost:8080/api/classes | Select-Object -First 1

$runtime = 'http://127.0.0.1:11434'
$chat = @{
    model = 'qwen2.5:7b-instruct-q4_K_M'
    messages = @(@{ role = 'user'; content = 'Reply with: Assistant ready.' })
    stream = $false
    options = @{ num_ctx = 2048; num_predict = 24 }
} | ConvertTo-Json -Depth 5
(Invoke-RestMethod -Uri "$runtime/api/chat" -Method Post -ContentType 'application/json' -Body $chat -TimeoutSec 120).message.content

$embed = @{
    model = 'bge-m3:567m'
    input = @('Warrior uses Rage.', 'Savaşçı öfke kullanır.')
} | ConvertTo-Json -Depth 3
$embedBody = [System.Text.Encoding]::UTF8.GetBytes($embed)
(Invoke-RestMethod -Uri "$runtime/api/embed" -Method Post -ContentType 'application/json; charset=utf-8' -Body $embedBody -TimeoutSec 120).embeddings |
    ForEach-Object { $_.Count }
```

`/health` confirms the API process is running. The gateway readiness endpoint returns 200 when the content database is healthy and the generation tag is installed. It returns 503 when either check fails within the two-second probe budget. The embedding tag is used by the setup smoke test. Readiness only reads the model inventory. The chat and embedding calls exercise inference and may load weights on the first request.

Run `docker compose exec -T ollama ollama ps` immediately after inference to see CPU/GPU placement. After checking the service, stop Ollama with `docker compose stop ollama`. Readiness should return 503 while `/health` and `http://localhost:8080/database/classes` still work. Use `docker compose start ollama` to recover and repeat the readiness check. Run `docker compose down` after the session to keep the downloaded weights in the named volume.

Run the isolated .NET API tests with `dotnet test tests/WoWiki.Assistant.Api.Tests`. The gateway tests are in `../gateway/tests/WoWiki.Gateway.Tests`.

## Setup smoke results

The December 1, 2026 local run used a fresh SQLite database. The gateway returned nine class records. Assistant readiness returned 200 with both models installed, 503 while Ollama was stopped and 200 after restart. The assistant liveness endpoint returned 200 during the outage. Chromium still rendered the Warrior record on the class page.

| Model | Installed digest | Result |
| --- | --- | --- |
| Qwen2.5 7B Instruct Q4 | `845dbda0ea48ed749caafd9e6037047aa19acfcfd82e704d7ca97d631a0b697e` | CPU generated an English sample in 21.8 s on first load and a Turkish sample in 4.0 s with the model already loaded. |
| BGE-M3 567M | `7907646426070047a77226ac3e684fbbe8410524f7b4a74d02837e43f2146bab` | CPU returned two finite 1,024-dimensional vectors from one English and one Turkish input in 6.0 s, including model load. |

The GPU overlay ran Qwen at 100% GPU on the RTX 4060. Ollama reported 46.6 s for the first English response and 0.18 s for the following short Turkish response. The named model volume remained after shutdown.

These are short inference smoke tests. Retrieval quality and answer correctness in both languages are measured in later steps.
