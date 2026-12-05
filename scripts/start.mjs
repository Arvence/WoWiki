import { execFile, spawn } from 'node:child_process'
import { readFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import { promisify } from 'node:util'
import concurrently from 'concurrently'

const exec = promisify(execFile)
const root = resolve(import.meta.dirname, '..')
const assistantDirectory = resolve(root, 'services/assistant')
const compose = ['compose', '-f', 'compose.yaml']
const gateway = 'http://localhost:8080'
const defaultRuntime = 'http://127.0.0.1:11434'
const coreOnly = process.argv.includes('--core')
const stop = new AbortController()
let startedOllama = false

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
  if (startedOllama) {
    await docker([...compose, 'stop', 'ollama']).catch((error) => console.warn(`Could not stop the WoWiki Ollama container: ${error.message}`))
  }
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
  const tags = `${origin}/api/tags`
  const canManageRuntime = origin === defaultRuntime || origin === 'http://localhost:11434'
  let inventory = await checkEndpoint(tags, signal, true)

  if (!hasModel(inventory, model)) {
    if (!canManageRuntime) throw new Error('The configured Ollama runtime is unavailable or is missing the configured generation model.')
    await ensureDocker(signal)
    const { stdout: activeServices } = await exec('docker', [...compose, 'ps', '--status', 'running', '--services'], { cwd: assistantDirectory, signal })
    const alreadyRunning = activeServices.split(/\s+/).includes('ollama')
    if (inventory && !alreadyRunning) throw new Error('Another Ollama runtime is using the default port. Install the configured model there or stop that runtime before starting WoWiki.')

    if (!alreadyRunning) {
      startedOllama = true
      const useGpu = process.env.WOWIKI_OLLAMA_DEVICE !== 'cpu'
        && await exec('nvidia-smi', ['-L'], { signal, timeout: 5000 }).then(() => true, () => false)
      const up = ['up', '-d', 'ollama']
      if (useGpu) {
        try {
          await docker([...compose, '-f', 'compose.gpu.yaml', ...up], signal)
        } catch {
          signal.throwIfAborted()
          console.warn('Ollama GPU startup failed. Starting Ollama in CPU mode.')
          await docker([...compose, ...up], signal)
        }
      } else {
        await docker([...compose, ...up], signal)
      }
    }

    await waitForEndpoints([tags], signal)
    inventory = await checkEndpoint(tags, signal, true)
    if (!hasModel(inventory, model)) {
      console.log(`Downloading the Ollama model ${model}.`)
      await docker([...compose, 'exec', '-T', 'ollama', 'ollama', 'pull', model], signal)
    }
  }

  console.log(`Warming up the Ollama model ${model} before starting WoWiki.`)
  const warm = AbortSignal.any([signal, AbortSignal.timeout(180_000)])
  const response = await fetch(`${origin}/api/chat`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ model, stream: false, messages: [{ role: 'user', content: 'Say ready.' }], options: { num_ctx: 4096, num_predict: 1 } }),
    signal: warm,
  }).catch(() => { throw new Error('Ollama did not finish warming up. Check the container logs or try CPU mode.') })
  if (!response.ok || !(await response.json()).done) throw new Error('Ollama could not generate a warm-up response. Check the configured model and container logs.')
}

function hasModel(inventory, model) {
  return Array.isArray(inventory?.models) && inventory.models.some((entry) => entry?.name === model)
}

async function ensureDocker(signal) {
  const engine = async () => (await exec('docker', ['info', '--format', '{{.OSType}}'], { signal, timeout: 10_000 })).stdout.trim()
  let type
  try {
    type = await engine()
  } catch (error) {
    signal.throwIfAborted()
    if (error.code === 'ENOENT') throw new Error('Docker CLI is required. Install Docker Desktop before using start:all.')
    if (process.platform !== 'win32') throw new Error('Start the Docker Linux engine before using start:all.')
    console.log('Starting Docker Desktop.')
    await docker(['desktop', 'start', '--timeout', '90'], signal)
    type = await engine()
  }
  if (type !== 'linux') throw new Error('WoWiki requires the Docker Linux engine for Ollama.')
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

function docker(args, signal) {
  return new Promise((resolve, reject) => {
    const command = spawn('docker', args, { cwd: assistantDirectory, signal, stdio: 'inherit', windowsHide: true })
    command.once('error', reject)
    command.once('close', (code) => code === 0 ? resolve() : reject(new Error(`docker ${args.join(' ')} exited with status ${code}.`)))
  })
}
