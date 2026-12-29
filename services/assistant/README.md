# WoWiki Assistant

WoWiki Assistant answers English questions about Classic Era classes, dungeons, quests, and item sources. Dungeon answers cover locations, listed level ranges, group sizes, and recorded bosses. Each answer links to the supporting record. For leveling, the Assistant asks for the player's level and faction when either is missing.

## How it works

1. YARP routes a question from WoWiki to the optional .NET 10 assistant service.
2. The assistant finds relevant records from WoWiki's public NestJS content API using names, structured fields and keyword matches.
3. Ollama runs Qwen locally to select class or dungeon fields. The .NET service checks those selections against the original records. For supported quests, leveling, and loot lookups, the service filters the structured records and renders answers directly.

The assistant API listens on `127.0.0.1:5300`. YARP exposes its readiness and question endpoints through WoWiki at `http://localhost:8080`. Open [the Database page](http://localhost:8080/database) and enter your question in **WoWiki AI Assistant**. The chat displays earlier turns while the page stays open. Each request is processed on its own. A citation opens the exact record and moves focus to its heading. You can also open or reload a link such as `/database/dungeons?record=1` directly.

The [class corpus and evaluation](tests/fixtures/README.md) explains how the public records were captured and how to run the offline keyword-search baseline. The [embedding comparison](tests/fixtures/README.md#compare-embedding-and-hybrid-retrieval) explains why keyword search is the selected retrieval method.

### Import Classic Era dungeon records

The [starter catalog](../../backend/Data/catalog/classic-era-dungeons.json) adds Ragefire Chasm to the existing sample dungeon collection. Its record includes the Classic Era map ID and a source URL. Run this from the repository root to add it to the active backend SQLite database, or set `BACKEND_DATABASE_PATH` to verify the import against a separate database.

```powershell
npm --prefix backend run db:import-dungeons -- Data/catalog/classic-era-dungeons.json
```

The importer validates the whole catalog before opening SQLite. It adds missing records by ID and name, so rerunning it preserves existing records and local edits. The Assistant reads the public dungeon API after import. Dungeon records contain reference level ranges and listed bosses. Item records supply the available loot information.

### Classic Era quests and loot

The starter catalog has quests near level 35 for both factions in Stranglethorn Vale and Desolace, plus a Deadmines reward quest. The three item examples cover a quest reward, a boss drop, and a crafting recipe. The database links to the Classic Era references used to check those records. Fresh databases seed the catalog automatically. Add it to an existing database with this command from the repository root.

```powershell
npm.cmd --prefix backend run db:import-adventure
```

Try “Where should I quest at level 35 as Horde?”, “Which quest gives Staff of Westfall?”, “Who drops Cruel Barb?”, or “How do I craft Heavy Bronze Mace?” Leveling answers suggest available quest records within one quest level of the character's current level and display known prerequisites. Loot and quest coverage is limited to the recorded examples. The Assistant declines requests for unsupported details such as drop rates and routes through an uncovered zone.

The historical class-only evaluation treated level 35 activities as out of scope. The development fixture now uses a spell training price question in that slot. Follow-up behavior for leveling is covered by the quest and loot browser test.

## Start locally

Run `npm run start:all` from the repository root. It starts WoWiki and the assistant, installs the Qwen model if it is missing from the managed Ollama container, and warms the model before printing the ready message. Then open [the Database page](http://localhost:8080/database) and use **WoWiki AI Assistant**.

To start the services separately, run `npm run start:core` from the repository root. In another terminal, start Ollama and the Assistant API from `services/assistant`:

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
  "answer": "Warrior uses Rage.",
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

The assistant retrieves at most three public class records, uses a 4,096-token context with at most 256 output tokens, and generates one response at a time. Model output is constrained to a JSON schema and the answer is plain text. The server constructs source links and checks every copied value against its supplied field. When a question refers to one unnamed class and its exact field clues match several candidates, the assistant asks which class the player means. Routine assistant logs record correlation IDs, timings, outcome, prompt token counts and selected class IDs.

Run the development evaluation through the gateway with real services and the pinned Qwen tag. The test runs all 24 development questions twice and logs response bodies and correlation IDs. The held-out set is reserved for release evaluation.

```powershell
$env:WOWIKI_ASSISTANT_EVAL_ORIGIN = 'http://localhost:8080'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~ScoresTheSelectedSet --logger 'console;verbosity=detailed'
Remove-Item Env:WOWIKI_ASSISTANT_EVAL_ORIGIN
postman collection run tests/fixtures/assistant-ask --env-var 'assistantOrigin=http://localhost:8080' --no-report-events
```

From the repository root, set `WOWIKI_E2E_ASSISTANT` before running `npm run test:e2e` to verify the browser journey on isolated ports and a fresh SQLite database. Use `fixture` for a controlled model reply with the real WoWiki services, `real` with local Ollama running, `offline` with the assistant omitted, or `model-offline` with local Ollama stopped. Unset `WOWIKI_E2E_ASSISTANT` for the core portfolio journeys.

The local browser demo at 1440 px and 390 px verified keyboard submission, the `classes:1` citation, visible Rage and the full description, history navigation, reload, and recovery from a missing record. With Qwen on the RTX 4060, the two supported requests took 1.61 and 1.21 seconds in the browser. Both requests for an armor unlock level returned `insufficient_evidence`.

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

### Release candidate evaluation

The release evaluation used a fresh starter SQLite database behind real NestJS and YARP. It used Ollama `0.40.14` on an RTX 4060 with 8 GiB VRAM and an Intel Core i5-12400F. Qwen occupied about 4.8 GB in Ollama with a 4,096-token context, 256 output tokens, and temperature 0. The default Compose setup also supports CPU inference. The development CPU measurements above show substantially longer response times on this machine.

Before running the held-out set, the development workload was run three times with three retrieved records and once with two. The two-record version changed only the `ResultLimit` constant in a temporary copy of the Assistant API. Both versions covered 12/12 answerable questions, returned 12/12 correct answers, and supported every citation. The baseline p50/p95 was **1,145/1,801 ms** over 72 requests. The alternative was **1,191/1,762 ms** over 24 requests. The alternative did not meet the pre-set 10% p50 improvement threshold, so the candidate retained three records. The baseline public answers and citations were identical across all three passes.

| Warm baseline measurement | Samples | p50 | p95 |
| --- | ---: | ---: | ---: |
| Entire gateway request | 72 | 1,145 ms | 1,801 ms |
| Content fetch | 72 | 0.79 ms | 1.31 ms |
| Retrieval and evidence preparation | 72 | 0.08 ms | 0.19 ms |
| Model HTTP call | 60 | 1,224 ms | 1,800 ms |
| Model load reported by Ollama | 60 | 0.82 ms | 1.20 ms |
| Prompt evaluation reported by Ollama | 60 | 47.61 ms | 75.22 ms |
| Token generation reported by Ollama | 60 | 1,181 ms | 1,716 ms |

There were zero warm timeouts. Twelve warm requests abstained before calling the model because the records contain no progression information. After restarting Ollama, the cold gateway request returned HTTP 200 in 11,474 ms, including 10,002 ms reported by Ollama for model loading. Two simultaneous requests returned 200 and 429 with `Retry-After`. The next request succeeded.

#### Held-out results

**Hold the release.** The frozen candidate met the retrieval, factual answer, citation and latency thresholds. It missed both uncertainty thresholds. Every displayed factual claim came from a public class field. Seven questions that needed clarification or abstention received real but irrelevant or incomplete facts instead.

| Measure | Result | Gate |
| --- | ---: | ---: |
| Answerable questions with every required record in the top three | 12/12 | ≥11/12 |
| Fully correct answers | 10/12 | ≥10/12 |
| Displayed factual claims supported by cited fields | 22/22 | All |
| Ambiguous questions clarified | 2/6 | ≥5/6 |
| Unsupported questions abstained | 3/6 | 6/6 |
| Warm gateway latency | p50 1,246 ms, p95 1,661 ms | p95 ≤20,000 ms |

All 24 cases received HTTP 200. There were zero timeouts, fabricated factual statements, invalid links, or private disclosures in the recorded responses. The run matched the expected status on 15/24 questions. The two answerable misses were unnecessary abstentions. The seven other misses were answers given without enough information to resolve the request. The fixture IDs below identify every miss in the frozen run.

| Cases | Expected behavior | Observed behavior |
| --- | --- | --- |
| `held-01-en`, `held-01-alt` | Use both role records to identify which of Paladin and Shaman lists tank | Abstained even though both records were retrieved |
| `held-07-en`, `held-07-alt` | Ask which Mage attribute the player means | Returned Mana or Mana and Cloth |
| `held-08-en`, `held-08-alt` | Ask which second game version the player means | Returned Paladin's Classic Era armor only |
| `held-10-alt` | Abstain on when Hunter gets a specific ability | Returned Hunter's general description |
| `held-12-en`, `held-12-alt` | Abstain on comparing Retail and Classic Era | Returned Mage's Classic Era resource only |

All three retrieval approaches placed every required source in the top three on the same 12 held-out answerable questions. Single-target top-1 was **8/8**, multi-source coverage was **4/4**, and macro recall@3 was **100%** for each. There were no retrieval misses on those 12 cases. Median ranking times were **0.084 ms** for lexical, **12.918 ms** for dense, and **13.056 ms** for hybrid. Dense and hybrid include the query embedding. Keep keyword search for this corpus.

The separate shapeshift diagnostic exposed a retrieval miss. “Which class changes form?” produced no lexical candidates, and the public API requested clarification. The same Qwen prompt supplied directly with `classes:7` selected Druid's `description` field, including the “versatile shapeshifter” text. Retrieval caused that diagnostic failure. The held-out misses above require better interpretation of the question and more reliable abstention even when relevant fields are available.

#### Final local verification

The frontend passed 117 tests and its production build. The backend passed lint, its build, and 36 tests. Release-configuration .NET tests passed for Auth (24), PDF (7), Gateway (15), and Assistant (82). The four opt-in .NET cases were run separately for the live evaluation. The local Postman smoke run passed all five assertions.

All seven core browser journeys passed. The assistant passed the two fixture-backed browser journeys, the assistant-offline and model-offline journeys, and three real-model journeys after restarting Ollama. The real desktop and mobile requests returned `classes:1` in 1,480 and 1,145 ms, and abstained on the unlock-level question in 53 and 59 ms. All nine source destinations opened the exact record and moved focus to its heading. The CI workflow now includes the deterministic assistant API and browser checks. Hosted results require a pushed pull request.

#### Reproduce the evaluation

For browser verification, the `real` mode creates a fresh seeded database and checks a sourced answer, an unsupported question, and direct navigation to all nine class records. To repeat outage and recovery, stop the local Ollama container, run `model-offline`, restart the container, and run `real` again. The `offline` mode verifies the site with the .NET assistant stopped.

For HTTP scoring, start the backend and gateway on the usual ports with a new `BACKEND_DATABASE_PATH` pointing to a disposable SQLite file. Start the .NET assistant and the pinned Ollama model separately as described above. The scorer first compares the public live classes with the frozen corpus. Run the cold test immediately after restarting Ollama, followed by the development and held-out runs.

```powershell
$env:WOWIKI_ASSISTANT_EVAL_ORIGIN = 'http://localhost:8080'
$env:WOWIKI_ASSISTANT_EVAL_SPLIT = 'dev'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~MeasuresAColdRequest --logger 'console;verbosity=detailed'
$env:WOWIKI_ASSISTANT_EVAL_RUNS = '3'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~ScoresTheSelectedSet --logger 'console;verbosity=detailed'
$env:WOWIKI_ASSISTANT_EVAL_SPLIT = 'held-out'
$env:WOWIKI_ASSISTANT_EVAL_RUNS = '1'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~ScoresTheSelectedSet --logger 'console;verbosity=detailed'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~DiagnosesTheShapeshiftParaphrase --logger 'console;verbosity=detailed'
$env:WOWIKI_RUN_OLLAMA_EXPERIMENT = '1'
dotnet test tests/WoWiki.Assistant.Api.Tests --filter FullyQualifiedName~ComparesLexicalDenseAndHybrid --logger 'console;verbosity=detailed'
Remove-Item Env:WOWIKI_ASSISTANT_EVAL_ORIGIN,Env:WOWIKI_ASSISTANT_EVAL_SPLIT,Env:WOWIKI_ASSISTANT_EVAL_RUNS,Env:WOWIKI_RUN_OLLAMA_EXPERIMENT
```

To reproduce the optimization comparison, copy only the Assistant API project to a temporary directory, set `ResultLimit` to `2` in the copy, and run it behind an isolated YARP destination pointed at that copy. Set `WOWIKI_ASSISTANT_EVAL_ORIGIN` to that gateway, `WOWIKI_ASSISTANT_EVAL_SPLIT` to `dev`, and `WOWIKI_ASSISTANT_EVAL_LIMIT` to `2`. Run `ScoresTheSelectedSet` again and clear those variables afterward. Keep the same seeded content, model, options and prompt. Third-party licenses are listed in [NOTICE.md](../../NOTICE.md).

The measured source was based on commit `58611591886a38b636c05f64cf6f8e3e56d738c9` plus the local player-interface and evaluation changes. These SHA-256 values identify the frozen inputs and source files with LF line endings.

| Input | SHA-256 |
| --- | --- |
| `classes.json` | `f9010cb8a0db0f01f6aeb72da776288a480a1d70191b8cbd977343e0aee6dd5b` |
| `evaluation-dev.json` | `67b1fb49612dae1198b2e01afe0a299a3d5e72565fea24bc323955f1a29d3a31` |
| `evaluation-held-out.json` | `b6123190a52c471d7bb3776d95847e3468068bcf1b92e6585f4ca4e363d19646` |
| `OllamaChatClient.cs` prompt and schema | `6e964fbf53021ab15ead1df0425b7d96aacef517cacfa8498b6bb4c0eca4f5b2` |
| `GroundedAnswerService.cs` | `9d21eb862d52863473eef47edc5b0953d9c256ec5c155e9abd795997a80d1667` |
| `LexicalRetriever.cs` | `9bb0e55bcc9418969f689a1aa7c47c6858867060cf9e4b4a87ceb744ea1d762a` |
| Qwen `qwen2.5:7b-instruct-q4_K_M` manifest | `845dbda0ea48ed749caafd9e6037047aa19acfcfd82e704d7ca97d631a0b697e` |
| `all-minilm:22m` manifest | `1b226e2802dbb772b5fc32a58f103ca1804ef7501331012de126ab22f67475ef` |
| Ollama `0.40.14` image | `ebaef4f4c5d93660e1f25f8ad085a112f51ccfb0e8458073e71793959dba91c9` |

The held-out test intentionally fails its acceptance thresholds on this candidate. Any follow-up tuning needs a fresh blind set before making a new release-quality claim.

### Fresh uncertainty evaluation

The [uncertainty fixture](tests/fixtures/evaluation-uncertainty.json) freezes 24 new English questions against the nine starter records. The acceptance thresholds are 10 of 12 fully supported answers, 5 of 6 relevant clarifications, and 6 of 6 correct declines. Every emitted answer line needs citation support and every source link must identify the exact record. The scorer reports retrieval and latency separately for this set.

With the pinned Ollama model and the gateway running against a disposable starter database, run this from the repository root. The fixture SHA-256 with LF line endings is `120494fd08bb2a99cf5326d622663be6bb3c4251d10f9a23e85458f23fd1b6ba`.

```powershell
$env:WOWIKI_ASSISTANT_EVAL_ORIGIN = 'http://localhost:8080'
$env:WOWIKI_ASSISTANT_EVAL_SPLIT = 'uncertainty'
dotnet test services/assistant/tests/WoWiki.Assistant.Api.Tests --configuration Release --filter 'FullyQualifiedName~ScoresTheSelectedSetAgainstTheLiveAskEndpoint' --logger 'console;verbosity=detailed'
Remove-Item Env:WOWIKI_ASSISTANT_EVAL_ORIGIN,Env:WOWIKI_ASSISTANT_EVAL_SPLIT
```

The December 12, 2026 live CPU run retrieved the required records for 12/12 answerable questions and scored 12/12 supported answers, 2/6 relevant clarifications, and 6/6 correct declines. All 20 emitted answer lines had citation support. There were zero invalid source links and zero HTTP errors. Median latency was 20.7 seconds and p95 was 33.6 seconds. The clarification gate failed. The Assistant declined two questions that needed a class or game version and returned class facts for two others that needed a field or a playstyle preference.

The live Database chat test at 390 px displayed all three reply types and opened the exact cited Warrior record.

## Setup smoke results

The December 1, 2026 local run used a fresh SQLite database. The gateway returned nine class records. Assistant readiness returned 200 with the configured generation model installed, 503 while Ollama was stopped and 200 after restart. The assistant liveness endpoint returned 200 during the outage. Chromium still rendered the Warrior record on the class page.

| Model | Installed digest | Result |
| --- | --- | --- |
| Qwen2.5 7B Instruct Q4 | `845dbda0ea48ed749caafd9e6037047aa19acfcfd82e704d7ca97d631a0b697e` | CPU generated an English sample in 21.8 s on first load. |

The GPU overlay ran Qwen at 100% GPU on the RTX 4060. Ollama reported 46.6 s for the first English response. The named model volume remained after shutdown.

These setup results use short generation smoke tests. The grounded answer evaluation checks questions against the supplied evidence separately.
