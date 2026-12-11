import { test, expect } from '../support/fixtures'
import type { AdminInvitation } from '../../src/services/adminInvitationService'

const endpoint = '**/user-api/api/v1/admin/invitations'
const settings = '/settings/user-management'
const link = 'http://127.0.0.1:5175/invite/accept#token=' + 'A'.repeat(43)
const replacementLink = 'http://127.0.0.1:5175/invite/accept#token=' + 'B'.repeat(42) + 'A'
const code = 'C'.repeat(21) + 'A'
const maskedEmail = 't***@example.test'
const first: AdminInvitation = {
  invitationId: '11111111-1111-4111-8111-111111111111', email: maskedEmail,
  status: 'Issued', initialRole: 'Writer', expiresAt: '2099-01-01T00:00:00Z',
  targetUserId: null, eTag: '"AAAAAAAAAAE="',
}
const second: AdminInvitation = {
  ...first, invitationId: '22222222-2222-4222-8222-222222222222', eTag: '"AAAAAAAAAAI="',
}
const applicant: AdminInvitation = {
  ...first, status: 'PendingApproval', candidateUid: 'fixture-candidate', candidateProvider: 'microsoft.com',
  candidateEmailMatches: false, verificationExpiresAt: '2099-01-01T00:00:00Z',
}

test.beforeEach(async ({ page, scenario }) => {
  await page.route('**/user-api/api/v1/users/me', route => route.fulfill({ json: {
    userId: scenario.users.admin.id,
    email: 'admin@example.test',
    userName: scenario.users.admin.name,
    thumbnailUrl: null,
    role: 'Admin',
    status: 'Active',
    claimsSync: { status: 'Synced', desiredVersion: 1, syncedVersion: 1 },
  } }))
})

test('招待を発行し、初回 URL をコピーしてから再発行と取消を行う', async ({ page, context, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  await context.grantPermissions(['clipboard-read', 'clipboard-write'])
  let items: AdminInvitation[] = []
  let writes = 0
  await page.route(endpoint + '?*', async route => {
    if (route.request().method() !== 'GET') return route.abort()
    await route.fulfill({ json: { items, totalItems: items.length } })
  })
  await page.route(endpoint, async route => {
    writes += 1
    expect(route.request().headers().authorization?.endsWith(':Admin')).toBe(true)
    expect(route.request().headers()['idempotency-key']).toBeTruthy()
    expect(route.request().postDataJSON()).toEqual({ email: 'fixture@example.test', initialRole: 'Writer' })
    items = [first]
    await route.fulfill({ status: 201, json: { invitationId: first.invitationId, expiresAt: first.expiresAt, url: link } })
  })
  await page.route(`${endpoint}/${first.invitationId}/reissue`, async route => {
    writes += 1
    expect(route.request().headers()['if-match']).toBe(first.eTag)
    expect(route.request().postData()).toBeNull()
    items = [second, { ...first, status: 'Revoked' }]
    await route.fulfill({ status: 201, json: { invitationId: second.invitationId, expiresAt: second.expiresAt, url: replacementLink } })
  })
  await page.route(`${endpoint}/${second.invitationId}`, async route => {
    writes += 1
    expect(route.request().method()).toBe('DELETE')
    expect(route.request().headers()['if-match']).toBe(second.eTag)
    expect(route.request().headers()['idempotency-key']).toBeTruthy()
    items = [{ ...second, status: 'Revoked' }, { ...first, status: 'Revoked' }]
    await route.fulfill({ status: 204 })
  })
  await page.goto('/settings')
  await page.getByRole('button', { name: /ユーザー管理/ }).click()
  await expect(page).toHaveURL(new RegExp(settings + '$'))
  await expect(page.getByRole('heading', { name: 'ユーザー管理' })).toBeVisible()
  await expect(page.getByRole('button', { name: /Add New User/ })).toHaveCount(0)
  const dialog = page.getByRole('dialog')
  await page.getByRole('button', { name: '招待を発行', exact: true }).click()
  await dialog.getByLabel('招待先メールアドレス').fill('fixture@example.test')
  await dialog.getByLabel('初期ロール').selectOption('Writer')
  await dialog.getByRole('button', { name: '招待を発行' }).evaluate(button => {
    const submit = button as HTMLButtonElement
    submit.click()
    submit.click()
  })
  await expect(dialog.getByLabel('招待 URL', { exact: true })).toHaveValue(link)
  await dialog.getByRole('button', { name: '招待 URLをコピー' }).click()
  await expect(dialog.getByRole('status')).toHaveText('コピーしました。')
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(link)
  await dialog.getByRole('button', { name: '完了' }).click()
  await expect(page.getByLabel('招待 URL', { exact: true })).toHaveCount(0)
  expect(await page.evaluate(value => !JSON.stringify([localStorage, sessionStorage]).includes(value), link)).toBe(true)
  const firstRow = page.getByRole('row').filter({ hasText: first.invitationId })
  await firstRow.getByRole('button', { name: '再発行', exact: true }).click()
  await dialog.getByRole('button', { name: '招待を再発行' }).click()
  await expect(dialog.getByLabel('招待 URL', { exact: true })).toHaveValue(replacementLink)
  await dialog.getByRole('button', { name: '完了' }).click()
  await expect(firstRow).toContainText('取消済み')
  const secondRow = page.getByRole('row').filter({ hasText: second.invitationId })
  await secondRow.getByRole('button', { name: '取消', exact: true }).click()
  await dialog.getByRole('button', { name: '招待を取り消す' }).click()
  await expect(secondRow).toContainText('取消済み')
  expect(writes).toBe(3)
})

test('発行応答が消失したときは同じ受付で確認し、URL を再表示しない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  const keys: (string | undefined)[] = []
  await page.route(endpoint + '?*', route => route.fulfill({ json: {
    items: keys.length ? [first] : [], totalItems: keys.length ? 1 : 0,
  } }))
  await page.route(endpoint, route => {
    keys.push(route.request().headers()['idempotency-key'])
    return keys.length === 1 ? route.abort()
      : route.fulfill({ json: { invitationId: first.invitationId, expiresAt: first.expiresAt } })
  })

  await page.goto(settings)
  await page.getByRole('button', { name: '招待を発行', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('招待先メールアドレス').fill('fixture@example.test')
  await dialog.getByRole('button', { name: '招待を発行' }).click()
  await expect(dialog.getByRole('alert')).toContainText('応答を確認できません')
  await expect(dialog.getByLabel('招待先メールアドレス')).toBeDisabled()
  await dialog.getByRole('button', { name: '同じ操作を再試行' }).click()
  await expect(dialog).toContainText('再発行してください')
  await expect(dialog.getByLabel('招待 URL', { exact: true })).toHaveCount(0)
  expect(keys).toHaveLength(2)
  expect(keys[0]).toBeTruthy()
  expect(keys[1]).toBe(keys[0])
})

test('確認根拠が揃うまで承認を防ぎ、照合失敗や同期待ちを区別する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  let status = applicant.status
  const keys: (string | undefined)[] = []
  await page.route(endpoint + '?*', route => route.fulfill({ json: { items: [{ ...applicant, status }], totalItems: 1 } }))
  await page.route(`${endpoint}/${first.invitationId}/approve`, route => {
    keys.push(route.request().headers()['idempotency-key'])
    expect(route.request().headers()['if-match']).toBe(first.eTag)
    expect(route.request().postDataJSON()).toEqual({
      candidateUid: applicant.candidateUid,
      code: keys.length === 1 ? 'D'.repeat(21) + 'A' : code,
      verificationMethod: 'AdminIdentityConfirmed', verificationBasis: 'KnownPhone', confirmEmailMismatch: true,
    })
    if (keys.length === 1) return route.fulfill({ status: 403, json: { code: 'invitation_challenge_incorrect' } })
    if (keys.length === 2) return route.fulfill({ status: 503, json: { code: 'authorization_unavailable' } })
    status = 'Accepted'
    return keys.length === 3
      ? route.fulfill({ status: 202, json: { status: 'PendingActivation' } })
      : route.fulfill({ json: { status: 'Active' } })
  })

  await page.goto(settings)
  const row = page.getByRole('row').filter({ hasText: first.invitationId })
  await expect(row).toContainText('Microsoft')
  await expect(row).toContainText('fixture-candidate')
  await expect(row).toContainText('招待先と不一致')
  await row.getByRole('button', { name: '本人確認と承認' }).click()
  const dialog = page.getByRole('dialog')
  const approve = dialog.getByRole('button', { name: '承認する' })
  await expect(approve).toBeDisabled()
  await dialog.getByLabel('確認根拠').selectOption('KnownPhone')
  await dialog.getByLabel('本人確認番号').fill('D'.repeat(21) + 'A')
  await dialog.getByLabel('既知の経路で本人とこの申請 UID を確認しました。').check()
  await expect(approve).toBeDisabled()
  expect(keys).toHaveLength(0)
  await dialog.getByLabel('招待先と異なるメールでの申請を本人に確認しました。').check()
  await approve.click()
  await expect(dialog.getByRole('alert')).toContainText('本人確認番号が一致しません')
  await dialog.getByLabel('本人確認番号').fill(code)
  await approve.click()
  await expect(dialog.getByRole('alert')).toContainText('応答を確認できません')
  await expect(dialog.getByText('承認が完了', { exact: false })).toHaveCount(0)
  await dialog.getByRole('button', { name: '同じ操作を再試行' }).click()
  await expect(dialog.getByRole('status')).toContainText('利用権限の同期を待っています')
  await dialog.getByRole('button', { name: '同期を再確認' }).click()
  await expect(dialog.getByRole('status')).toContainText('承認が完了し、利用権限が反映されました')
  expect(keys).toHaveLength(4)
  expect(keys[0]).not.toBe(keys[1])
  expect(keys.slice(1)).toEqual(Array(3).fill(keys[1]))
})

for (const [httpStatus, nextStatus, message] of [
  [412, 'Revoked', '招待の状態が変わりました'],
  [410, 'Expired', '招待が取り消されたか期限が切れました'],
] as const) {
  test(`承認中の状態変更（${httpStatus}）の後は一覧を更新し、古い内容で再送しない`, async ({ page, scenario, signIn }) => {
    await signIn(scenario.users.admin)
    let status = applicant.status
    await page.route(endpoint + '?*', route => route.fulfill({ json: { items: [{ ...applicant, status }], totalItems: 1 } }))
    await page.route(`${endpoint}/${first.invitationId}/approve`, route => {
      status = nextStatus
      return route.fulfill({ status: httpStatus, json: { code: httpStatus === 412 ? 'etag_mismatch' : 'invitation_unavailable' } })
    })
    await page.goto(settings)
    await page.getByRole('button', { name: '本人確認と承認' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('確認根拠').selectOption('InPerson')
    await dialog.getByLabel('本人確認番号').fill(code)
    await dialog.getByLabel('既知の経路で本人とこの申請 UID を確認しました。').check()
    await dialog.getByLabel('招待先と異なるメールでの申請を本人に確認しました。').check()
    await dialog.getByRole('button', { name: '承認する' }).click()
    await expect(dialog.getByRole('alert')).toContainText(message)
    await expect(dialog.getByRole('status')).toHaveCount(0)
    await dialog.getByRole('button', { name: '閉じて一覧を確認' }).click()
    const row = page.getByRole('row').filter({ hasText: first.invitationId })
    await expect(row).toContainText(nextStatus === 'Revoked' ? '取消済み' : '期限切れ')
    await expect(row.getByRole('button', { name: '本人確認と承認' })).toHaveCount(0)
    await expect(row.getByRole('button', { name: '再発行' })).toBeEnabled()
  })
}

test('非管理者は招待管理画面へ移動できない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.reader)
  await page.goto(settings)
  await expect(page.getByRole('heading', { name: 'アクセス権限がありません' })).toBeVisible()
  await expect(page.getByRole('heading', { name: '招待管理' })).toHaveCount(0)
})

test('最新の管理権限を失った場合は招待の操作を表示しない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  await page.route(endpoint + '?*', route => route.fulfill({ status: 403, json: { code: 'admin_required' } }))
  await page.goto(settings)
  const panel = page.getByRole('region', { name: '招待管理' })
  await expect(panel.getByRole('alert')).toContainText('最新の管理者権限が必要です')
  await expect(panel.getByRole('button', { name: '招待を発行' })).toBeDisabled()
  await expect(page.getByRole('heading', { name: 'ユーザー管理' })).toBeVisible()
})

test('手動メール確認コードを発行し、確認済みの申請だけをメール経由で承認する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.admin)
  let listed: AdminInvitation = { ...applicant, candidateEmailMatches: true, verificationExpiresAt: '2020-01-01T00:00:00Z' }
  await page.route(endpoint + '?*', route => route.fulfill({ json: { items: [listed], totalItems: 1 } }))
  await page.route(`${endpoint}/${first.invitationId}/mailbox-challenge`, route => {
    expect(route.request().headers()['if-match']).toBe(first.eTag)
    return route.fulfill({ json: { email: 'fixture@example.test', expiresAt: first.expiresAt, code } })
  })
  await page.route(`${endpoint}/${first.invitationId}/approve`, route => {
    expect(route.request().headers()['if-match']).toBe(second.eTag)
    expect(route.request().postDataJSON()).toEqual({
      candidateUid: applicant.candidateUid,
      verificationMethod: 'MailboxChallengeConfirmed', verificationBasis: 'InvitationMailbox',
    })
    listed = { ...listed, status: 'Accepted' }
    return route.fulfill({ json: { status: 'Active' } })
  })
  await page.goto(settings)
  const dialog = page.getByRole('dialog')
  const check = page.getByRole('button', { name: '本人確認と承認' })
  await check.click()
  await expect(dialog.getByRole('option', { name: '招待先メールの確認済みコード' })).toHaveCount(0)
  await expect(dialog.getByRole('option', { name: '対面' })).toBeDisabled()
  await dialog.getByRole('button', { name: '閉じる', exact: true }).click()
  await page.getByRole('button', { name: 'メール確認コードを発行' }).click()
  await dialog.getByRole('button', { name: 'メール確認コードを発行' }).click()
  await expect(dialog.getByLabel('メール確認コード', { exact: true })).toHaveValue(code)
  await dialog.getByRole('button', { name: '完了' }).click()
  await expect(page.getByLabel('メール確認コード', { exact: true })).toHaveCount(0)
  listed = { ...listed, eTag: second.eTag, mailboxVerifiedUntil: first.expiresAt }
  await page.getByRole('button', { name: '招待一覧を更新' }).click()
  await expect(page.getByRole('table', { name: '招待一覧' })).toContainText('確認済み')
  await check.click()
  await dialog.getByLabel('確認根拠').selectOption('InvitationMailbox')
  await expect(dialog.getByRole('button', { name: '承認する' })).toBeDisabled()
  await dialog.getByLabel('招待先メールの所有確認とこの申請 UID を確認しました。').check()
  await dialog.getByRole('button', { name: '承認する' }).click()
  await expect(dialog.getByRole('status')).toContainText('利用権限が反映されました')
})
