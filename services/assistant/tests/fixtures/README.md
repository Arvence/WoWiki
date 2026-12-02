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

[Development questions](evaluation-dev.json) are available for tuning. Keep the [held-out questions](evaluation-held-out.json) reserved until the search and answer settings are fixed. Each split has 24 cases across 12 question families. Each family keeps one English and one Turkish variant together. Each language has six answerable, three ambiguous and three unsupported cases per split.

- **Answerable.** Check each required source ID and value against the snapshot. Answers may use equivalent phrasing or translate common terms such as Rage to Öfke. Preserve class identity and the meaning of each required fact. `acceptedAnswer` is an example of valid wording.
- **Ambiguous.** Ask a focused follow-up about the missing referent, criterion or meaning. A conditional explanation can help the player choose what to clarify.
- **Unsupported.** State what the records cannot establish. A short contextual statement is acceptable if it follows from the snapshot. Use `reason` and `disallowedInferences` to check the boundary.

Score each case in the question's language. The fixture tests verify unique case IDs, split separation, counts and all required field values. Synthetic cases for duplicate or malformed records, absent evidence, changed or deleted records, conflicting fields and instruction-like descriptions live in the content client tests. Score model behavior separately when search and answer generation are connected.

Leveling questions such as “What should I do at level 35?” require sourced Classic Era zone or activity recommendations. Useful additions include recommended level ranges, faction requirements and quest prerequisites, group requirements for dungeons, and guides that explain why an activity fits the player's goals. The class corpus leaves those questions unanswered.
