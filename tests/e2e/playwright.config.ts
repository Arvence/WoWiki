import { defineConfig } from '@playwright/test'
import { join, resolve } from 'node:path'

const root = resolve(__dirname, '../..')
const directory = process.env.WOWIKI_E2E_DIRECTORY
if (!directory) throw new Error('Use npm run test:e2e to prepare isolated test databases and services.')
const serviceEnvironment = { ASPNETCORE_ENVIRONMENT: 'Development', DOTNET_ENVIRONMENT: 'Development' }
const assistant = process.env.WOWIKI_E2E_ASSISTANT
if (assistant && !['fixture', 'real', 'offline', 'model-offline'].includes(assistant)) throw new Error('Invalid WOWIKI_E2E_ASSISTANT mode.')

export default defineConfig({
  testDir: '.',
  testIgnore: assistant ? 'portfolio.spec.ts' : 'assistant.spec.ts',
  outputDir: join(root, 'test-results'),
  fullyParallel: false,
  workers: 1,
  forbidOnly: Boolean(process.env.CI),
  retries: 0,
  timeout: 30_000,
  reporter: 'list',
  use: {
    baseURL: 'http://localhost:18080',
    browserName: 'chromium',
    viewport: { width: 1440, height: 1000 },
    timezoneId: 'Europe/Istanbul',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  webServer: [
    ...(assistant === 'fixture' ? [{
      name: 'Model fixture',
      command: 'node tests/e2e/assistant-model.fixture.mjs',
      cwd: root,
      url: 'http://127.0.0.1:15434/health',
    }] : []),
    ...(assistant && assistant !== 'offline' ? [{
      name: 'Assistant',
      command: 'dotnet WoWiki.Assistant.Api.dll --urls http://127.0.0.1:15300',
      cwd: join(directory, 'assistant'),
      url: 'http://127.0.0.1:15300/health',
      env: {
        ...serviceEnvironment,
        Assistant__ContentBaseUrl: 'http://127.0.0.1:15000/',
        Assistant__OllamaBaseUrl: assistant === 'fixture' ? 'http://127.0.0.1:15434/' : 'http://127.0.0.1:11434/',
      },
    }] : []),
    {
      name: 'Auth',
      command: 'dotnet WoWiki.Auth.Api.dll --urls http://localhost:15100',
      cwd: join(directory, 'auth'),
      url: 'http://localhost:15100/health',
      env: { ...serviceEnvironment, ConnectionStrings__AuthDatabase: `Data Source=${join(directory, 'auth.db')};Foreign Keys=True`, RateLimiting__AuthAttempts__PermitLimit: '100' },
    },
    {
      name: 'Backend',
      command: 'node dist/main.js',
      cwd: join(root, 'backend'),
      url: 'http://127.0.0.1:15000/api/health',
      env: { BACKEND_PORT: '15000', BACKEND_DATABASE_PATH: join(directory, 'backend.db'), AUTH_SERVICE_URL: 'http://localhost:15100' },
    },
    {
      name: 'Frontend',
      command: 'npm run dev -- --port 13000 --host 127.0.0.1',
      cwd: join(root, 'frontend'),
      url: 'http://127.0.0.1:13000',
    },
    {
      name: 'Gateway',
      command: 'dotnet WoWiki.Gateway.dll --urls http://localhost:18080',
      cwd: join(directory, 'gateway'),
      url: 'http://localhost:18080/gateway/health',
      env: {
        ...serviceEnvironment,
        ReverseProxy__Clusters__auth__Destinations__development__Address: 'http://localhost:15100/',
        ReverseProxy__Clusters__backend__Destinations__development__Address: 'http://127.0.0.1:15000/',
        ReverseProxy__Clusters__frontend__Destinations__development__Address: 'http://127.0.0.1:13000/',
        ReverseProxy__Clusters__assistant__Destinations__development__Address: 'http://127.0.0.1:15300/',
      },
    },
  ],
})
