import { fileURLToPath } from 'node:url'
import { defineConfig } from '@playwright/test'
import baseConfig from '../../playwright.config'
import { emulatorUrl, projectId } from './settings'

const cwd = fileURLToPath(new URL('../../', import.meta.url))
const startHost = 'dotnet ../MovieRegistry.E2EHost/bin/Debug/net10.0/MovieRegistry.E2EHost.dll --auth-emulator'

export default defineConfig({
  ...baseConfig,
  testDir: '.',
  workers: 1,
  retries: 0,
  reporter: 'list',
  outputDir: '../../test-results/emulator',
  use: { ...baseConfig.use, baseURL: 'http://127.0.0.1:5176', trace: 'off', screenshot: 'off' },
  webServer: [
    {
      cwd,
      command: `firebase emulators:start --only auth --config e2e/emulator/firebase.json --project ${projectId} --non-interactive`,
      url: `${emulatorUrl}/emulator/v1/projects/${projectId}/config`,
      timeout: 180_000,
      reuseExistingServer: false,
      gracefulShutdown: { signal: 'SIGTERM', timeout: 5_000 },
    },
    {
      cwd,
      command: process.env.PLAYWRIGHT_E2E_PREBUILT === 'true'
        ? startHost : `dotnet build ../MovieRegistry.E2EHost -m:1 --nologo && ${startHost}`,
      url: 'http://127.0.0.1:5200/__test/health',
      timeout: 180_000,
      reuseExistingServer: false,
      gracefulShutdown: { signal: 'SIGTERM', timeout: 5_000 },
    },
    {
      cwd,
      command: 'node node_modules/vite/bin/vite.js --config e2e/emulator/vite.config.ts',
      url: 'http://127.0.0.1:5176/login',
      timeout: 60_000,
      reuseExistingServer: false,
    },
  ],
})
