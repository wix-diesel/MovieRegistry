import { test, expect } from '../support/fixtures'

const configuredBase = process.env.VITE_ANNOUNCEMENTS_BASE_URL || '/announcement-content'
const base = new URL(configuredBase.replace(/\/+$/, '') + '/', 'http://127.0.0.1:5175')
const item = {
  id: 'search-update',
  title: '映画検索の改善',
  publishedAt: '2025-11-01T09:00:00+09:00',
  category: 'feature',
  important: true,
  summary: '検索条件を追加しました。',
  file: 'articles/search-update.md',
}

test('announcements navigation, direct links and read status persistence', async ({ page, signIn }) => {
  await signIn()
  const requests: string[] = []
  await page.route(base.href + '**', async route => {
    const request = route.request()
    const requestHeaders = await request.allHeaders()
    expect(requestHeaders).not.toHaveProperty('authorization')
    expect(requestHeaders).not.toHaveProperty('cookie')
    const path = new URL(request.url()).pathname
    requests.push(path)
    const headers = { 'Access-Control-Allow-Origin': 'http://127.0.0.1:5175' }
    await route.fulfill(path.endsWith('index.json')
      ? { json: [item], headers }
      : { body: '## 主な変更点\n\n- 検索条件を追加しました。', contentType: 'text/markdown', headers })
  })
  await page.goto('/top')
  await page.getByRole('link', { name: 'お知らせ（未読1件）' }).click()
  const latest = page.getByRole('region', { name: '最新のお知らせ' })
  await expect(latest.getByText('重要')).toBeVisible()
  await expect(latest.getByText('未読')).toBeVisible()
  expect(requests.filter(path => path.endsWith('.md'))).toHaveLength(0)
  await latest.getByRole('link', { name: /映画検索の改善/ }).click()
  await expect(page).toHaveURL(/\/announcements\/search-update$/)
  await expect(page.getByRole('heading', { name: '主な変更点' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'お知らせ（未読1件）' })).toHaveCount(0)
  await page.getByRole('link', { name: 'お知らせ一覧へ' }).click()
  await page.reload()
  await expect(latest.getByRole('link', { name: /映画検索の改善/ })).toBeVisible()
  await expect(latest.getByText('未読')).toHaveCount(0)
  await page.goto('/announcements/search-update')
  await expect(page.getByRole('heading', { name: '主な変更点' })).toBeVisible()

  await page.setViewportSize({ width: 390, height: 844 })
  await page.locator('.site-header').getByRole('link', { name: 'お知らせ', exact: true }).click()
  await expect(latest).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390)
})

test('an announcement outage leaves catalog navigation usable', async ({ page, signIn }) => {
  await signIn()
  await page.route(base.href + 'index.json', route => route.fulfill({
    status: 503,
    headers: { 'Access-Control-Allow-Origin': 'http://127.0.0.1:5175' },
  }))
  await page.goto('/announcements')
  await expect(page.getByRole('alert')).toContainText('お知らせを読み込めませんでした。')
  await page.getByRole('navigation', { name: 'メインメニュー' }).getByRole('link', { name: '映画', exact: true }).click()
  await expect(page).toHaveURL(/\/movies$/)
  await expect(page.getByRole('heading', { name: '映画一覧', exact: true })).toBeVisible()
})
