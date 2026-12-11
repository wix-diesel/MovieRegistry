import { test, expect } from '../support/fixtures'

const profileUrl = '**/user-api/api/v1/users/me'

test('Firebase の利用者は UserManager 停止中も映画を閲覧できる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.reader)
  await page.route(profileUrl, route => route.fulfill({ status: 503, json: { code: 'profile_unavailable' } }))

  await page.goto(`/movies/${scenario.movieId}`)
  await expect(page.getByRole('heading', { name: 'E2E作品 001', exact: true })).toBeVisible()

  await page.goto('/settings/user-management')
  await expect(page.getByRole('heading', { name: 'アクセス権限がありません' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'ユーザー管理' })).toHaveCount(0)
})

test('Firebase の Admin も UserManager 停止中は管理画面へ入れない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  await page.route(profileUrl, route => route.fulfill({ status: 503, json: { code: 'profile_unavailable' } }))

  await page.goto('/settings/user-management')
  await expect(page.getByRole('heading', { name: 'ユーザーサービスを一時的に利用できません' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'ユーザー管理' })).toHaveCount(0)
})

test('登録状態の取得が 503 の場合は再試行し、未申請の場合は招待へ進む', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  let unavailable = true
  await page.route('**/user-api/api/v1/users/me/registration', route => unavailable
    ? route.fulfill({ status: 503, json: { code: 'authorization_unavailable' } })
    : route.fulfill({ json: { status: 'NotRegistered', invitationId: null, mailboxVerified: false } }))

  await page.goto('/movies')
  await expect(page).toHaveURL(/\/registration-pending$/)
  await expect(page.getByRole('alert')).toHaveText('利用状況を確認できませんでした。時間をおいて再試行してください。')
  await expect(page.getByRole('button', { name: 'ログアウト' })).toBeVisible()
  await expect(page.getByRole('link', { name: '招待を確認' })).toHaveCount(0)

  unavailable = false
  await page.getByRole('button', { name: '利用状況を確認' }).click()
  await expect(page.getByText('利用を始めるには、管理者から届いた招待リンクを開いてください。')).toBeVisible()
  await page.getByRole('link', { name: '招待を確認' }).click()
  await expect(page).toHaveURL(/\/invite\/accept$/)
  await expect(page.getByRole('link', { name: '利用状況を確認' })).toBeVisible()
})

test('プロフィールの 401 が連続した場合は再ログインを表示する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.reader)
  let attempts = 0
  await page.route(profileUrl, route => {
    attempts += 1
    return route.fulfill({ status: 401 })
  })

  await page.goto('/user-settings')
  await expect(page.getByRole('heading', { name: '再ログインが必要です' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'ログアウト' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'プロフィール設定' })).toHaveCount(0)
  expect(attempts).toBe(2)
})

test('Firebase の Admin はプロフィールの 403 と降格後も管理画面へ入れない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  let forbidden = true
  await page.route(profileUrl, route => forbidden
    ? route.fulfill({ status: 403, json: { code: 'profile_forbidden' } })
    : route.fulfill({ json: {
      userId: scenario.users.admin.id,
      role: 'User',
      status: 'Active',
      claimsSync: { status: 'Synced', desiredVersion: 1, syncedVersion: 1 },
    } }))
  let adminRequests = 0
  page.on('request', request => {
    if (new URL(request.url()).pathname === '/user-api/api/v1/admin/users') adminRequests += 1
  })

  for (const deniedByApi of [true, false]) {
    forbidden = deniedByApi
    await page.goto('/settings/user-management')
    await expect(page.getByRole('heading', { name: 'アクセス権限がありません' })).toBeVisible()
  }
  expect(adminRequests).toBe(0)
})
