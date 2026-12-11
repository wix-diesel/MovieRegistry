import type { Page } from '@playwright/test'
import { expect, test } from '../support/fixtures'

const widths = [{ width: 1440, height: 900 }, { width: 320, height: 720 }]
const expectNoPageOverflow = (page: Page) =>
  expect.poll(() => page.evaluate(() =>
    document.documentElement.scrollWidth - document.documentElement.clientWidth,
  )).toBe(0)

test('ログイン画面は両方のプロバイダーと公式ボタン画像を表示する', async ({ page }) => {
  await page.goto('/login')
  const google = page.getByRole('button', { name: 'Sign in with Google' })
  const microsoft = page.getByRole('button', { name: 'Microsoft でログイン' })
  for (const viewport of widths) {
    await page.setViewportSize(viewport)
    await expect(google).toBeVisible()
    await expect(microsoft).toBeVisible()
    await expect.poll(() => google.locator('img').evaluate(img => img instanceof HTMLImageElement ? img.naturalWidth : 0)).toBeGreaterThan(0)
    await expectNoPageOverflow(page)
  }
  await google.focus()
  await page.keyboard.press('Tab')
  await expect(microsoft).toBeFocused()
})

test('利用状況の取得中・失敗と長いアカウント名を表示し、キーボードで招待の確認に進める', async ({ page, scenario, signIn }) => {
  const name = 'LongAccountName'.repeat(16)
  await signIn({ ...scenario.users.noRole, name })
  const endpoint = '**/user-api/api/v1/users/me/registration'
  let finishRequest = () => {}
  const pending = new Promise<void>(resolve => { finishRequest = resolve })
  await page.route(endpoint, async route => {
    await pending
    await route.fulfill({ status: 503 })
  })

  await page.goto('/registration-pending')
  try {
    await expect(page.getByRole('status')).toContainText('確認しています')
    await expect(page.getByRole('button', { name: '利用状況を確認' })).toBeDisabled()
  } finally {
    finishRequest()
  }
  await expect(page.getByRole('alert')).toBeVisible()
  await page.unroute(endpoint)
  await page.route(endpoint, route => route.fulfill({ json: { status: 'NotRegistered', mailboxVerified: false } }))
  await page.getByRole('button', { name: '利用状況を確認' }).press('Enter')
  await expect(page.getByText('未登録', { exact: true })).toBeVisible()
  await expect(page.getByText(name)).toBeVisible()
  for (const viewport of widths) {
    await page.setViewportSize(viewport)
    await expectNoPageOverflow(page)
  }
  await page.getByRole('link', { name: '招待を確認' }).press('Enter')
  await expect(page).toHaveURL(/\/invite\/accept$/)
  await expect(page.getByRole('heading', { name: '招待の確認' })).toBeVisible()
  for (const viewport of widths) {
    await page.setViewportSize(viewport)
    await expectNoPageOverflow(page)
  }
  await page.getByRole('link', { name: '利用状況を確認' }).press('Enter')
  await expect(page).toHaveURL(/\/registration-pending$/)
})

test('プロフィールとユーザー管理は長い表示名や画像未登録でも画面幅に収まる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  const name = 'LongProfileName'.repeat(6)
  const grant = { role: 'Admin', status: 'Active',
    claimsSync: { status: 'Synced', desiredVersion: 1, syncedVersion: 1, pendingActions: 0 } }
  await page.route('**/user-api/api/v1/users/me', route => route.fulfill({ json: {
    ...grant, userId: scenario.users.admin.id, userName: name, email: 'admin@example.test', thumbnailUrl: null,
  } }))
  const endpoint = '**/user-api/api/v1/admin/users?*'
  const item = { ...grant, userId: '11111111-1111-4111-8111-111111111111', userName: name,
    email: 'longaddress'.repeat(22) + '@example.test', thumbnailUrl: null,
    createdAt: '2026-01-01T00:00:00Z', lastLoginAt: null, eTag: '"AAAAAAAAAAE="',
  }
  let finishRequest = () => {}
  const pending = new Promise<void>(resolve => { finishRequest = resolve })
  await page.route(endpoint, async route => {
    await pending
    await route.fulfill({ status: 503 })
  })
  await page.route('**/user-api/api/v1/admin/invitations?*', route =>
    route.fulfill({ json: { items: [], totalItems: 0 } }))

  await page.goto('/user-settings')
  await expect(page.getByLabel('表示名')).toHaveValue(name)
  await expect(page.getByText('画像が登録されていません。')).toBeVisible()
  for (const viewport of widths) {
    await page.setViewportSize(viewport)
    await expectNoPageOverflow(page)
  }

  await page.goto('/settings/user-management')
  try {
    await expect(page.getByText('ユーザー一覧を読み込み中…')).toBeVisible()
  } finally {
    finishRequest()
  }
  const users = page.getByRole('region', { name: 'ユーザー一覧', exact: true })
  await expect(users.getByRole('alert')).toBeVisible()
  let items: typeof item[] = []
  await page.unroute(endpoint)
  await page.route(endpoint, route => route.fulfill({ json: { items, totalItems: items.length,
    summary: { totalCount: items.length, activeCount: 0, pendingCount: 0 } } }))
  await users.getByRole('button', { name: 'ユーザー一覧を再取得' }).press('Enter')
  await expect(users.getByText('ユーザーが登録されていません。')).toBeVisible()
  await expect(page.getByText('該当する招待はありません。')).toBeVisible()

  items = [item]
  await page.reload()
  const row = users.getByRole('row').filter({ hasText: name })
  await expect(row).toBeVisible()
  for (const viewport of widths) {
    await page.setViewportSize(viewport)
    await expectNoPageOverflow(page)
    const edit = row.getByRole('button', { name: 'ロール変更' })
    await edit.press('Enter')
    const roleDialog = page.getByRole('dialog', { name: 'ロールを変更' })
    await expect(roleDialog.getByLabel('ロール')).toBeFocused()
    expect(await roleDialog.evaluate(node => node.scrollWidth - node.clientWidth)).toBe(0)
    await page.keyboard.press('Escape')
    await expect(roleDialog).toHaveCount(0)
    await expect(edit).toBeFocused()

    const invite = page.getByRole('button', { name: '招待を発行', exact: true })
    await invite.press('Enter')
    const invitationDialog = page.getByRole('dialog', { name: '招待を発行' })
    await expect(invitationDialog.getByLabel('招待先メールアドレス')).toBeFocused()
    expect(await invitationDialog.evaluate(node => node.scrollWidth - node.clientWidth)).toBe(0)
    await page.keyboard.press('Escape')
    await expect(invitationDialog).toHaveCount(0)
    await expect(invite).toBeFocused()
  }
})
