# Class corpus and evaluation

[classes.json](classes.json) freezes the nine public first-run WoWiki class records for Classic Era. The [manifest](classes.manifest.json) records the HTTP source, seed commit, exact fields and SHA-256. The snapshot takes one public class record per document and uses `classes:<id>` as its source identifier. Use `GET /api/classes/{id}` to inspect the original fields. IDs are scoped to this dataset.

The assistant content client projects only `id`, `name`, `roles`, `resource`, `armor` and `description`. Fields absent from a record remain missing. For example, Druid's resource is the literal string `Mana, Rage, or Energy`. A record may provide a class's armor label without establishing when that armor becomes usable. The dataset uses public first-run records and excludes the archived demo and player data. See [WoWiki's intellectual property notice](../../../../NOTICE.md) for third-party attribution.

## Reproduce the snapshot

From the repository root, start a seeded backend in a separate PowerShell session. Choose an unused loopback port and a fresh temporary directory outside the existing database paths.

```powershell
npm.cmd --prefix backend run build
$corpusDirectory = Join-Path ([IO.Path]::GetTempPath()) ("wowiki-corpus-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $corpusDirectory | Out-Null
$env:BACKEND_HOST = '127.0.0.1'
$env:BACKEND_PORT = '15080'
$env:BACKEND_DATABASE_PATH = Join-Path $corpusDirectory 'seed.db'
$env:TASKFORGE_URL = ''
$env:TASKFORGE_API_KEY = ''
node backend/dist/main.js
```

In another terminal, capture to a new file. Use the same port as above.

```powershell
$corpusOutput = Join-Path ([IO.Path]::GetTempPath()) ("wowiki-classes-" + [Guid]::NewGuid().ToString('N') + '.json')
dotnet run --file services/assistant/tests/fixtures/CaptureClassCorpus.cs -- http://127.0.0.1:15080 $corpusOutput
Get-FileHash -LiteralPath $corpusOutput,'services/assistant/tests/fixtures/classes.json' -Algorithm SHA256
```

The tool reuses the assistant's HTTP projection and refuses to overwrite the output. The snapshot uses UTF-8 without a BOM, LF, two-space indentation and no trailing newline. Compare the printed hash with the manifest. Repeat against a second fresh database to reproduce first-run behavior. Stop the temporary backend after the checks.

## Score the evaluation

[Development questions](evaluation-dev.json) are available for tuning. Keep the [held-out questions](evaluation-held-out.json) reserved until the search and answer settings are fixed. Each split has 24 English cases across 12 question families. Each family keeps two phrasings of the same question together. Each split has 12 answerable, six ambiguous and six unsupported cases.

- **Answerable.** Check each required source ID and value against the snapshot. Accept equivalent English phrasing that preserves the class identity and the meaning of each required fact. `acceptedAnswer` is an example of valid wording.
- **Ambiguous.** Ask a focused follow-up about the missing referent, criterion or meaning. A conditional explanation can help the player choose what to clarify.
- **Unsupported.** State what the records cannot establish. A short contextual statement is acceptable if it follows from the snapshot. Use `reason` and `disallowedInferences` to check the boundary.

Score responses in English. The fixture tests verify unique case IDs, split separation, English language tags, counts and all required field values. Synthetic cases for duplicate or malformed records, absent evidence, changed or deleted records, conflicting fields and instruction-like descriptions live in the content client tests. Score model behavior separately when search and answer generation are connected.

Leveling questions such as “What should I do at level 35?” require sourced Classic Era zone or activity recommendations. Useful additions include recommended level ranges, faction requirements and quest prerequisites, group requirements for dungeons, and guides that explain why an activity fits the player's goals. The class corpus leaves those questions unanswered.

## Run the lexical baseline

Restore the test project's dependencies once. Run the development evaluation from the repository root. It uses the frozen local snapshot and reads only the development questions.

```powershell
dotnet test services/assistant/tests/WoWiki.Assistant.Api.Tests --configuration Release --no-restore --filter 'FullyQualifiedName~RetrievalEvaluationTests' --logger 'console;verbosity=detailed'
```

The assistant ranker uses a common document shape with a source ID, a title and labeled fields. Class-specific mappings live in the class projection. The ranker normalizes case, punctuation and whitespace, then puts exact title matches first. It scores an exact title at 100, each exact structured term at 10, each remaining title keyword at four and each description keyword at one. Ties go to the ordinal source ID. It returns up to three records. The frontend search scans site-wide content and requires every query term to match, so its results serve a different purpose.

| Measure | Development baseline |
| --- | ---: |
| Single-target questions with the correct first result | 6/6 |
| Macro recall at three, averaged across answerable questions | 100% |
| Answerable questions with every required source in the top three | 12/12 |
| Comparison questions with every required source in the top three | 6/6 |
| Local median warm ranking time across 24 cases | About 0.1 ms |

The output includes each case ID, expected and retrieved source IDs, contributing matches and elapsed ranking time. Timing starts after loading and projecting the corpus and warming the ranker. The sample traces put Warrior first for its resource and include both Mage and Rogue for their armor comparison.

All-required coverage has reached the ceiling of this development set. The separate diagnostic “Which class changes form?” returns zero hits. Druid's description uses “shapeshifter,” so the paraphrase shares no useful keywords with the record. Other queries can retrieve a relevant record whose fields cannot answer the question. For instance, Warrior's armor label provides no unlock level. These are retrieval measurements. The answer-generation evaluation will check how the assistant handles those cases.
