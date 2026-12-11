import { test, expect } from '../support/fixtures'
import type { AdminClaimsSyncState, AdminUserListItem } from '../../src/models/adminUser'

const endpoint = '**/user-api/api/v1/admin/users'
const settings = '/settings/user-management'
const targetId = '11111111-1111-4111-8111-111111111111'
const synced: AdminClaimsSyncState = {
  status: 'Synced', desiredVersion: 1, syncedVersion: 1, pendingActions: 0, lastError: null,
}
const target: AdminUserListItem = {
  userId: targetId,
  userName: '管理対象テストユーザー',
  email: 'fixture@example.test',
  thumbnailUrl: null,
  role: 'Admin',
  status: 'Active',
  createdAt: '2026-01-01T00:00:00Z',
  lastLoginAt: null,
  eTag: '"AAAAAAAAAAE="',
  claimsSync: synced,
}
const listing = (items: AdminUserListItem[]) => ({
  items, totalItems: items.length, summary: { totalCount: items.length, activeCount: 0, pendingCount: 0 },
})

test.beforeEach(async ({ page, scenario }) => {
  await page.route('**/user-api/api/v1/users/me', route => route.fulfill({ json: {
    userId: scenario.users.admin.id,
    role: 'Admin',
    status: 'Active',
    claimsSync: synced,
  } }))
  await page.route('**/user-api/api/v1/admin/invitations?*', route => route.fulfill({ status: 503 }))
})

test('招待 API が停止中でも降格、停止、再同期、再開、論理削除を確認できる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  let current = target
  const writes: string[] = []
  const keys: string[] = []
  await page.route(endpoint + '?*', route => route.fulfill({ json: listing([current]) }))
  await page.route(new RegExp(`/user-api/api/v1/admin/users/${targetId}(?:/.*)?$`), async route => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (request.method() === 'GET') return route.fulfill({ json: current.claimsSync })

    const key = request.headers()['idempotency-key'] ?? ''
    expect(key).toBeTruthy()
    keys.push(key)
    if (path.endsWith('/claims-sync')) {
      expect(request.method()).toBe('POST')
      expect(request.postData()).toBeNull()
      writes.push('sync')
      if (current.claimsSync?.status === 'Unknown' && writes.filter(kind => kind === 'sync').length === 1) {
        return route.fulfill({ status: 202, json: current.claimsSync })
      }
      current = {
        ...current,
        status: current.status === 'PendingActivation' ? 'Active' : current.status,
        eTag: '"AAAAAAAAAAU="',
        claimsSync: { ...synced, desiredVersion: current.claimsSync?.desiredVersion ?? 1, syncedVersion: current.claimsSync?.desiredVersion ?? 1 },
      }
      return route.fulfill({ json: current.claimsSync })
    }

    expect(request.headers()['if-match']).toBe(current.eTag)
    if (path.endsWith('/role')) {
      expect(request.postDataJSON()).toEqual({ role: 'Writer' })
      writes.push('role')
      current = {
        ...current, role: 'Writer', eTag: '"AAAAAAAAAAI="',
        claimsSync: { ...synced, status: 'Error', desiredVersion: 2, pendingActions: 9, lastError: 'private-fixture-error' },
      }
    } else if (path.endsWith('/status')) {
      const input = request.postDataJSON() as { status: string }
      writes.push(input.status)
      current = input.status === 'Suspended'
        ? { ...current, status: 'Suspended', eTag: '"AAAAAAAAAAM="',
          claimsSync: { ...synced, status: 'Unknown', desiredVersion: 3, pendingActions: 11 } }
        : { ...current, status: 'PendingActivation', eTag: '"AAAAAAAAAAQ="',
          claimsSync: { ...synced, status: 'Pending', desiredVersion: 4, syncedVersion: 3, pendingActions: 4 } }
    } else {
      expect(request.method()).toBe('DELETE')
      expect(request.postData()).toBeNull()
      writes.push('delete')
      current = { ...current, status: 'Deleted', claimsSync: { ...synced, status: 'Pending', desiredVersion: 5, syncedVersion: 4 } }
    }
    return route.fulfill({ status: 202, json: current })
  })

  await page.goto(settings)
  const row = page.getByRole('row').filter({ hasText: target.userName })
  const dialog = page.getByRole('dialog')
  await row.getByRole('button', { name: 'ロール変更' }).click()
  await dialog.getByLabel('ロール', { exact: true }).selectOption('Writer')
  await dialog.getByRole('button', { name: '変更を保存' }).evaluate(button => {
    const submit = button as HTMLButtonElement
    submit.click()
    submit.click()
  })
  await expect(page.getByText(/DB に変更を保存しました.*同期エラー/)).toBeVisible()
  await expect(row).toContainText('Writer')
  await expect(row).toContainText('目標 2 / 同期済み 1')
  await expect(page.getByText('private-fixture-error')).toHaveCount(0)
  await row.getByRole('button', { name: '利用停止' }).click()
  await dialog.getByRole('button', { name: '利用を停止する' }).click()
  await expect(row).toContainText('利用停止中')
  await expect(row).toContainText('同期結果不明')
  await expect(row.getByRole('button', { name: '利用再開' })).toBeDisabled()
  await row.getByRole('button', { name: '同期詳細' }).click()
  await expect(dialog).toContainText('セッションの失効')
  await dialog.getByRole('button', { name: '再同期する' }).click()
  await expect(dialog.getByRole('status')).toContainText('反映は保留中')
  await dialog.getByRole('button', { name: '再同期する' }).click()
  await expect(dialog.getByRole('status')).toContainText('反映を確認しました')
  await dialog.getByRole('button', { name: '閉じる' }).click()
  await expect(row).toContainText('目標 3 / 同期済み 3')

  await row.getByRole('button', { name: '利用再開' }).click()
  await dialog.getByRole('button', { name: '利用を再開する' }).click()
  await expect(row).toContainText('権限の反映待ち')
  await expect(row).toContainText('同期待ち')
  await row.getByRole('button', { name: '同期詳細' }).click()
  await expect(dialog).toContainText('アカウントの有効化')
  await dialog.getByRole('button', { name: '最新状態を取得' }).click()
  await expect(dialog).toContainText('同期待ち')
  await dialog.getByRole('button', { name: '再同期する' }).click()
  await expect(dialog.getByRole('status')).toContainText('反映を確認しました')
  await dialog.getByRole('button', { name: '閉じる' }).click()
  await expect(row).toContainText('利用中')

  await row.getByRole('button', { name: '論理削除' }).click()
  await expect(dialog).toContainText('映画の個人データ、監査履歴は保持')
  await dialog.getByRole('button', { name: '論理削除する' }).click()
  await expect(row).toContainText('削除済み')
  await expect(row.getByRole('button')).toHaveCount(1)
  await expect(row.getByRole('button', { name: '同期詳細' })).toBeEnabled()
  expect(writes).toEqual(['role', 'Suspended', 'sync', 'sync', 'Active', 'sync', 'delete'])
  expect(new Set(keys).size).toBe(writes.length)
})

test('自己操作を表示せず、ETag 競合後は最新の版を使い、最後の管理者の保護を表示する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  const self = { ...target, userId: scenario.users.admin.id, userName: '操作する管理者' }
  let current = target
  const versions: (string | undefined)[] = []
  await page.route(endpoint + '?*', route => route.fulfill({ json: listing([self, current]) }))
  await page.route(`${endpoint}/${targetId}/role`, route => {
    versions.push(route.request().headers()['if-match'])
    if (versions.length === 1) {
      current = { ...current, eTag: '"AAAAAAAAAAI="' }
      return route.fulfill({ status: 412, json: { code: 'etag_mismatch', detail: 'private-fixture-error' } })
    }
    return route.fulfill({ status: 409, json: { code: 'last_active_admin' } })
  })
  await page.goto(settings)
  const selfRow = page.getByRole('row').filter({ hasText: self.userName })
  await expect(selfRow).toContainText('自分のアカウント')
  await expect(selfRow.getByRole('button')).toHaveCount(1)
  const row = page.getByRole('row').filter({ hasText: target.userName })
  const dialog = page.getByRole('dialog')
  for (const message of ['他の操作でユーザー情報が更新されました', '最後の有効な管理者']) {
    await row.getByRole('button', { name: 'ロール変更' }).click()
    await dialog.getByLabel('ロール', { exact: true }).selectOption('User')
    await dialog.getByRole('button', { name: '変更を保存' }).click()
    await expect(page.getByText(message, { exact: false })).toBeVisible()
    await expect(dialog).toHaveCount(0)
    await expect(row).toContainText('Admin')
  }
  expect(versions).toEqual([target.eTag, current.eTag])
  await expect(page.getByText('private-fixture-error')).toHaveCount(0)
})

test('非管理者は一覧や書き込み API を呼び出さない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.reader)
  let requests = 0
  await page.route(endpoint + '**', async route => {
    requests += 1
    await route.abort()
  })
  await page.goto(settings)
  await expect(page.getByRole('heading', { name: 'アクセス権限がありません' })).toBeVisible()
  expect(requests).toBe(0)
})

for (const [status, code, message] of [
  [403, 'claims_stale', '最新の管理者権限が必要です'],
  [503, 'authorization_unavailable', '最新の管理者権限を確認できません'],
] as const) {
  test(`管理 API の ${status} 後は操作を閉じ、安全な案内だけを表示する`, async ({ page, scenario, signIn }) => {
    await signIn(scenario.users.admin)
    let authorized = true
    let writes = 0
    const denial = { status, json: { code, detail: 'private-fixture-error' } }
    await page.route(endpoint + '?*', route => route.fulfill(authorized ? { json: listing([target]) } : denial))
    await page.route(`${endpoint}/${targetId}/status`, route => {
      writes += 1
      authorized = false
      return route.fulfill(denial)
    })
    await page.goto(settings)
    await page.getByRole('button', { name: '利用停止' }).click()
    await page.getByRole('dialog').getByRole('button', { name: '利用を停止する' }).click()
    await expect(page.getByRole('alert')).toContainText(message)
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'ロール変更' })).toHaveCount(0)
    await page.getByRole('button', { name: 'ユーザー一覧を再取得' }).click()
    await expect(page.getByRole('alert')).toContainText(message)
    await expect(page.getByRole('button', { name: '同期詳細' })).toHaveCount(0)
    await expect(page.getByText('private-fixture-error')).toHaveCount(0)
    await expect(page.getByText('DB に変更を保存しました', { exact: false })).toHaveCount(0)
    expect(writes).toBe(1)
  })
}
