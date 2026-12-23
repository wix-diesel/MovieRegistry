import { test, expect } from '../support/fixtures'
import type { TestIdentity } from '../support/types'
import type { DocumentVersion } from '../../src/models/document'

test.use({ viewport: { width: 360, height: 700 }, timezoneId: 'America/Los_Angeles' })

test('登録前の指定版ページで読込を再試行し、取消済みの全文と日本時間を表示する', async ({ page, scenario }) => {
  const identity: TestIdentity = { ...scenario.users.noRole, scenarioId: scenario.scenarioId }
  await page.addInitScript(user => {
    if (location.pathname === '/documents/terms/2') {
      sessionStorage.setItem('movie-registry-e2e-login-user', JSON.stringify(user))
    }
  }, identity)

  const versionResponse: DocumentVersion = {
    kind: 'Terms',
    version: 2,
    body: [
      '## 第1条',
      '本文です。\n\n<iframe src="/document-embed"></iframe>',
      '| 内容 | 補足 |\n| --- | --- |\n| ' + '説明'.repeat(100) + ' | 詳細 |',
      '最後の段落です。',
    ].join('\n\n'),
    changes: '説明を追記しました。\n表を追加しました。',
    publishedAt: '2026-12-19T16:00:00Z',
    effectiveAt: '2026-12-20T15:00:00Z',
    cancelledAt: '2026-12-20T14:00:00Z',
    requiresAction: true,
  }
  const methods: string[] = []
  await page.route('**/user-api/api/v1/documents/Terms/versions/2', route => {
    methods.push(route.request().method())
    return methods.length === 1 ? route.fulfill({ status: 503 }) : route.fulfill({ json: versionResponse })
  })
  const writes: string[] = []
  page.on('request', request => {
    const path = new URL(request.url()).pathname
    if (path.startsWith('/user-api/') && !['GET', 'HEAD'].includes(request.method())) writes.push(path)
  })

  await page.goto('/documents/terms/2')
  await expect(page).toHaveURL(/\/login$/)
  await page.getByRole('button', { name: 'Sign in with Google' }).click()
  await expect(page).toHaveURL(/\/documents\/terms\/2$/)
  await expect(page.getByRole('heading', { name: '利用規約（第2版）' })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveText('文書を読み込めませんでした。')
  await page.getByRole('button', { name: '再読み込み' }).click()
  await expect(page.getByRole('heading', { name: '第1条' })).toBeVisible()
  await expect(page.getByText('最後の段落です。')).toBeVisible()
  await expect(page.getByText('説明を追記しました。 表を追加しました。')).toBeVisible()
  await expect(page.locator('time')).toHaveText([
    '2026年12月20日 1:00:00（日本時間）',
    '2026年12月21日 0:00:00（日本時間）',
    '2026年12月20日 23:00:00（日本時間）',
  ])
  await expect(page.getByText('取消済み', { exact: false })).toBeVisible()
  await expect(page.locator('iframe')).toHaveCount(0)
  await expect(page.getByRole('table')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
  expect(methods).toEqual(['GET', 'GET'])
  expect(writes).toEqual([])
})
