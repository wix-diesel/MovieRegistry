import { defineConfig, devices } from '@playwright/test'

const startHost = 'dotnet ../MovieRegistry.E2EHost/bin/Debug/net10.0/MovieRegistry.E2EHost.dll'

export default defineConfig({
  testDir: './e2e/specs',
  fullyParallel: true,
  forbidOnly: Boolean(process.env.CI),
  retries: process.env.CI ? 1 : 0,
  workers: 2,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL: 'http://127.0.0.1:5175',
    actionTimeout: 10_000,
    navigationTimeout: 15_000,
    launchOptions: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH
      ? { executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH, args: ['--no-sandbox'] }
      : undefined,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: [
    {
      command: process.env.PLAYWRIGHT_E2E_PREBUILT === 'true'
        ? startHost
        : `dotnet build ../MovieRegistry.E2EHost -m:1 --nologo && ${startHost}`,
      url: 'http://127.0.0.1:5199/__test/health',
      timeout: 180_000,
      reuseExistingServer: false,
      gracefulShutdown: { signal: 'SIGTERM', timeout: 5_000 },
    },
    {
      command: 'node node_modules/vite/bin/vite.js --config e2e/vite.config.ts',
      url: 'http://127.0.0.1:5175/login',
      timeout: 60_000,
      reuseExistingServer: false,
    },
  ],
})
