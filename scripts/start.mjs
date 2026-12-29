import { readFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import concurrently from 'concurrently'

const root = resolve(import.meta.dirname, '..')
const assistantDirectory = resolve(root, 'services/assistant')
const gateway = 'http://localhost:8080'
const coreOnly = process.argv.includes('--core')
const stop = new AbortController()

const interrupt = () => stop.abort()
process.once('SIGINT', interrupt)
process.once('SIGTERM', interrupt)

try {
  if (!coreOnly) await prepareOllama(stop.signal)
  stop.signal.throwIfAborted()
  await startServices(stop.signal)
} catch (error) {
  if (!stop.signal.aborted) {
    console.error(`WoWiki startup failed: ${error.message}`)
    process.exitCode = 1
  }
} finally {
  process.off('SIGINT', interrupt)
  process.off('SIGTERM', interrupt)
}

async function startServices(signal) {
  const names = ['backend', 'frontend', 'auth', 'pdf', 'gateway']
  const checks = [gateway, `${gateway}/api/health`, 'http://localhost:5100/health', 'http://localhost:5200/health', `${gateway}/gateway/health`]
  if (!coreOnly) {
    names.push('assistant')
    checks.push(`${gateway}/api/assistant/ready`)
  }

  const { commands, result } = concurrently(names.map((name) => ({ name, command: `npm run start:${name}` })), {
    cwd: root,
    killOthersOn: ['success', 'failure'],
    prefixColors: ['auto'],
  })
  const exited = result.then(() => true, () => false)
  const checksStop = new AbortController()
  try {
    const ready = await Promise.race([
      waitForEndpoints(checks, AbortSignal.any([signal, checksStop.signal])).then(() => true),
      exited.then(() => false),
    ])
    if (!ready) throw new Error('A service exited before WoWiki was ready. Check its output above.')

    console.log(`\nWoWiki is ready: ${gateway}`)
    if (!coreOnly) console.log(`Test the assistant: ${gateway}/database`)
    if (!await exited && !signal.aborted) throw new Error('A WoWiki service stopped. Check its output above.')
  } finally {
    checksStop.abort()
    commands.forEach((command) => command.kill())
    await exited
  }
}

async function prepareOllama(signal) {
  const settings = JSON.parse(await readFile(resolve(assistantDirectory, 'src/WoWiki.Assistant.Api/appsettings.json'), 'utf8')).Assistant
  const origin = new URL(process.env.Assistant__OllamaBaseUrl || settings.OllamaBaseUrl).origin
  const model = process.env.Assistant__GenerationModel || settings.GenerationModel
  const inventory = await checkEndpoint(`${origin}/api/tags`, signal, true)
  signal.throwIfAborted()
  if (!Array.isArray(inventory?.models)) {
    throw new Error(`Start Ollama at ${origin} to use the Assistant, or run npm run start:core.`)
  }
  if (!inventory.models.some((entry) => entry?.name === model)) {
    throw new Error(`Install ${model} in Ollama before starting the Assistant.`)
  }

  console.log(`Warming up the Ollama model ${model} before starting WoWiki.`)
  const warm = AbortSignal.any([signal, AbortSignal.timeout(180_000)])
  const response = await fetch(`${origin}/api/chat`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ model, stream: false, messages: [{ role: 'user', content: 'Say ready.' }], options: { num_ctx: 4096, num_predict: 1 } }),
    signal: warm,
  }).catch(() => { throw new Error('Ollama did not finish warming up. Check the Ollama process.') })
  if (!response.ok || !(await response.json()).done) throw new Error('Ollama could not generate a warm-up response. Check the configured model.')
}

async function waitForEndpoints(urls, signal) {
  const deadline = AbortSignal.any([signal, AbortSignal.timeout(60_000)])
  let pending = urls
  while (pending.length > 0 && !deadline.aborted) {
    const results = await Promise.all(pending.map((url) => checkEndpoint(url, deadline)))
    pending = pending.filter((_, index) => !results[index])
    if (pending.length) await delay(600, undefined, { signal: deadline }).catch(() => {})
  }
  signal.throwIfAborted()
  if (pending.length > 0) throw new Error(`Timed out waiting for ${pending.join(', ')}.`)
}

async function checkEndpoint(url, signal, readJson = false) {
  try {
    const response = await fetch(url, { signal: AbortSignal.any([signal, AbortSignal.timeout(2500)]) })
    if (readJson && response.ok) return await response.json()
    await response.body?.cancel()
    return response.ok
  } catch {
    return false
  }
}
