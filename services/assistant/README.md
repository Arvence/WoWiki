# WoWiki Assistant

WoWiki Assistant is a local AI project for players browsing the WoWiki game database. The first release will help players look up and compare Classic classes. Questions, answers and the assistant interface will be in English. Answers will link to the supporting WoWiki records so players can verify the details. When the available records leave a question unanswered, the assistant will say what information is missing.

## How it works

1. YARP routes a question from WoWiki to the optional .NET 10 assistant service.
2. The assistant finds relevant records from WoWiki's public NestJS content API using names, structured fields and keyword matches.
3. Ollama runs Qwen locally. Qwen selects fields from the retrieved records. The .NET service checks the selection against the original records and builds the English answer and source links.

The assistant API listens on `127.0.0.1:5300`. YARP exposes its readiness and question endpoints through WoWiki at `http://localhost:8080`. The React question interface is planned separately.

The [class corpus and evaluation](tests/fixtures/README.md) explains how the public records were captured and how to run the offline keyword-search baseline. The [embedding comparison](tests/fixtures/README.md#compare-embedding-and-hybrid-retrieval) explains why keyword search is the selected retrieval method.

## Start locally

Start the usual WoWiki services from the repository root with `npm run start:all`. In another terminal, start Ollama from `services/assistant`:

```powershell
docker info --format '{{.OSType}}'
docker compose config --quiet
docker compose up -d
docker compose exec -T ollama ollama pull qwen2.5:7b-instruct-q4_K_M
docker compose exec -T ollama ollama list
dotnet run --project src/WoWiki.Assistant.Api
```

Docker Desktop must be running with the Linux engine selected. The first download includes the Ollama image and the Qwen model. The Compose service runs on CPU by default, publishes port 11434 on IPv4 loopback and stores the weights in the `ollama-models` volume.

The initial setup used Ollama `0.40.14` with image digest `sha256:ebaef4f4c5d93660e1f25f8ad085a112f51ccfb0e8458073e71793959dba91c9`.

On Docker Desktop for Windows with the WSL2 backend and a supported NVIDIA GPU, start the same service with the GPU overlay. Keep the base Compose command for CPU mode.

```powershell
docker compose -f compose.yaml -f compose.gpu.yaml up -d
```

The appsettings defaults point at the standard local ports. Override them when running an isolated instance. Set `Assistant__ContentBaseUrl` or `Assistant__OllamaBaseUrl` to an HTTP(S) origin and `Assistant__GenerationModel` to the installed generation tag.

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
```

`/health` confirms the API process is running. The gateway readiness endpoint returns 200 when the content database is healthy and the generation tag is installed. It returns 503 when either check fails within the two-second probe budget. Readiness only reads the model inventory. The chat call exercises inference and may load weights on the first request.

Run `docker compose exec -T ollama ollama ps` immediately after inference to see CPU/GPU placement. After checking the service, stop Ollama with `docker compose stop ollama`. Readiness should return 503 while `/health` and `http://localhost:8080/database/classes` still work. Use `docker compose start ollama` to recover and repeat the readiness check. Run `docker compose down` after the session to keep the downloaded weights in the named volume.

Run the isolated .NET API tests with `dotnet test tests/WoWiki.Assistant.Api.Tests`. The gateway tests are in `../gateway/tests/WoWiki.Gateway.Tests`.

## Ask a question

Send a JSON object with one English `question` of 1 to 500 characters. Each request stands on its own.

```powershell
$body = @{ question = 'What resource does Warrior use?' } | ConvertTo-Json -Compress
Invoke-RestMethod http://localhost:8080/api/assistant/ask -Method Post -ContentType 'application/json' -Body $body |
    ConvertTo-Json -Depth 5
```

```json
{
  "status": "answered",
  "answer": "Warrior lists Rage as its resource.",
  "sources": [{ "id": "classes:1", "title": "Warrior", "fields": ["resource"], "href": "/database/classes?record=1" }]
}
```

| HTTP | Status | Meaning |
| --- | --- | --- |
| 200 | `answered` | The response cites the public class fields used in the answer. |
| 200 | `needs_clarification` | Add the missing detail in a new, self-contained question. |
| 200 | `insufficient_evidence` | The available class records cannot support an answer. |
| 400 | `invalid_question` | Submit one nonblank question within the length limit. |
| 429 | `busy` | The assistant is processing another request. Responses from the assistant include `Retry-After: 1`. |
| 503 | `content_unavailable` | The public class feed could not be loaded within its three-second budget. |
| 503 | `model_unavailable` | The model failed to return a valid selection within its 60-second budget. |

The assistant retrieves at most three public class records, uses a 4,096-token context with at most 256 output tokens, and generates one response at a time. Model output is constrained to a JSON schema and the answer is plain text. The server constructs source links and checks every copied value against its supplied field. When a question refers to one unnamed class and its exact field clues match several candidates, the assistant asks which class the player means. Browser navigation to a cited record is part of the frontend integration. Routine assistant logs record correlation IDs, timings, outcome, prompt token counts and selected class IDs.

Run the development evaluation through the gateway with real services and the pinned Qwen tag. The test runs all 24 development questions twice and logs response bodies and correlation IDs. The held-out set is reserved for release evaluation.

```powershell
$env:WOWIKI_ASSISTANT_EVAL_ORIGIN = 'http://localhost:8080'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~GroundedAnswerEvaluationTests --logger 'console;verbosity=detailed'
Remove-Item Env:WOWIKI_ASSISTANT_EVAL_ORIGIN
postman collection run tests/fixtures/assistant-ask --env-var 'assistantOrigin=http://localhost:8080' --no-report-events
```

### Development-set results

The development runs used the pinned Qwen model in local Ollama CPU mode, real YARP and NestJS, and a fresh SQLite database. All nine public class records matched the checked-in corpus. The held-out questions were reserved for release evaluation.

| Run | Expected outcomes | Supported factual sentences | Median response time |
| --- | ---: | ---: | ---: |
| 1 | 24/24 | 18/18 | 12.07 s |
| 2 | 24/24 | 18/18 | 11.28 s |

The public answers and citations were identical across both runs. The largest development prompt used 502 tokens. A 500-character question for the listed armor of three classes used 570 prompt tokens and returned all three citations in 55.9 seconds. A cold request exceeded the 60-second budget during setup and returned `model_unavailable`.

- **Warrior's resource:** The API returned “Warrior lists Rage as its resource.” The citation points to the `resource` field on `classes:1`.
- **Armor of the class that can use Energy:** The API returned `needs_clarification` with no sources. Both Rogue and Druid match the resource clue.
- **Activities at level 35:** The API returned `insufficient_evidence` with no sources. The corpus covers class facts.

## Setup smoke results

The December 1, 2026 local run used a fresh SQLite database. The gateway returned nine class records. Assistant readiness returned 200 with the configured generation model installed, 503 while Ollama was stopped and 200 after restart. The assistant liveness endpoint returned 200 during the outage. Chromium still rendered the Warrior record on the class page.

| Model | Installed digest | Result |
| --- | --- | --- |
| Qwen2.5 7B Instruct Q4 | `845dbda0ea48ed749caafd9e6037047aa19acfcfd82e704d7ca97d631a0b697e` | CPU generated an English sample in 21.8 s on first load. |

The GPU overlay ran Qwen at 100% GPU on the RTX 4060. Ollama reported 46.6 s for the first English response. The named model volume remained after shutdown.

These setup results use short generation smoke tests. The grounded answer evaluation checks questions against the supplied evidence separately.
