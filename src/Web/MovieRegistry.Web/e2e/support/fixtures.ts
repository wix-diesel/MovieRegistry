import { test as base, expect, type BrowserContext, type Page } from '@playwright/test'
import type { Scenario, TestIdentity, TestUser } from './types'

interface Fixtures {
  scenarioHost: string
  friendsEnabled: boolean
  scenario: Scenario
  signIn: (user?: TestUser, context?: BrowserContext) => Promise<void>
}

export const test = base.extend<Fixtures>({
  context: async ({ context }, provide) => {
    await context.route('**/*', route => {
      const host = new URL(route.request().url()).hostname
      return host === '127.0.0.1' || host === 'localhost' ? route.continue() : route.abort()
    })
    await provide(context)
  },
  scenarioHost: ['http://127.0.0.1:5199', { option: true }],
  friendsEnabled: [false, { option: true }],
  scenario: async ({ request, scenarioHost, friendsEnabled }, provide) => {
    const response = await request.post(`${scenarioHost}/__test/scenarios`, { timeout: 30_000, params: { friendsEnabled } })
    expect(response.ok(), await response.text()).toBeTruthy()
    const scenario = await response.json() as Scenario
    try { await provide(scenario) }
    finally {
      const cleanup = await request.delete(`${scenarioHost}/__test/scenarios/${scenario.scenarioId}`)
      expect(cleanup.ok()).toBeTruthy()
    }
  },
  signIn: async ({ context, scenario, friendsEnabled }, provide) => {
    await provide(async (user = scenario.users.reader, target = context) => {
      const identity: TestIdentity = { ...user, scenarioId: scenario.scenarioId }
      if (friendsEnabled) {
        await target.addInitScript(() => { Object.assign(globalThis, { movieRegistryE2EFriends: 'true' }) })
      }
      await target.addCookies([{ name: 'e2e-scenario', value: scenario.scenarioId, url: 'http://127.0.0.1' }])
      await target.addInitScript((value: TestIdentity) => {
        localStorage.setItem('movie-registry-e2e-user', JSON.stringify(value))
      }, identity)
    })
  },
})

export { expect }

export const png = {
  name: 'e2e.png', mimeType: 'image/png',
  buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWQAAAABJRU5ErkJggg==', 'base64'),
}

export async function savedMovie(page: Page, title: string) {
  await page.goto('/movies/new')
  await page.getByLabel('邦題', { exact: true }).fill(title)
  await page.getByLabel('制作年', { exact: true }).fill('2025')
  await page.getByRole('button', { name: '映画を登録' }).click()
  await expect(page).toHaveURL(/\/movies\/\d+$/)
  return Number(new URL(page.url()).pathname.split('/').at(-1))
}

export async function confirmNextDialog(page: Page, accept = true) {
  page.once('dialog', async dialog => { if (accept) await dialog.accept(); else await dialog.dismiss() })
}
