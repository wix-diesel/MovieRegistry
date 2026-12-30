import { devices } from '@playwright/test'
import type { DocumentVersion } from '../../src/models/document'
import { test, expect } from '../support/fixtures'
import type { TestIdentity } from '../support/types'

const invitationUrl = '/invite/accept'
const previewUrl = '**/user-api/api/v1/invitations/preview'
const acceptUrl = '**/user-api/api/v1/invitations/accept'
const documentsUrl = '**/user-api/api/v1/documents'
const registrationUrl = '**/user-api/api/v1/users/me/registration'
const documentStatusUrl = '**/user-api/api/v1/users/me/documents'
const fakeToken = 'A'.repeat(43)
const fakeCode = 'A'.repeat(22)
const combinedConfirmation = '利用規約に同意し、プライバシーポリシーを確認しました'
const emptyDocumentStatus = { serverTime: '2026-12-23T00:00:00Z', nextEffectiveAt: null, requiredActions: [], documents: [] }
const terms = { kind: 'Terms', version: 1, action: 'Agree' } as const
const privacy = { kind: 'Privacy', version: 1, action: 'Acknowledge' } as const
const redirectKey = 'movie-registry-invitation-redirect'
const pendingRegistration = {
  status: 'PendingApproval',
  invitationId: '11111111-1111-4111-8111-111111111111',
  verificationExpiresAt: '2099-01-01T00:00:00Z',
  mailboxVerified: false,
}

for (const screen of [
  { name: 'スマホ', viewport: { width: 360, height: 700 } },
  { name: 'PC', viewport: { width: 1280, height: 800 } },
]) {
  test(`${screen.name}で新規登録し、設定から両文書の履歴を開いて戻る`, async ({ page, scenario, signIn }) => {
    await signIn(scenario.users.noRole)
    await page.setViewportSize(screen.viewport)
    const userName = '新規利用者'
    const active = { ...pendingRegistration, status: 'Active' }
    let accepts = 0
    await page.route(previewUrl, route => route.fulfill({ json: { kind: 'New', requiredActions: [terms, privacy] } }))
    await page.route(acceptUrl, route => {
      expect(route.request().postDataJSON()).toEqual({
        token: fakeToken, userName, actions: [{ ...terms, confirmed: true }, { ...privacy, confirmed: true }],
      })
      accepts += 1
      return route.fulfill({ json: active })
    })
    await page.route(registrationUrl, route => route.fulfill({ json: active }))
    await page.route(documentStatusUrl, route => route.fulfill({ json: {
      ...emptyDocumentStatus,
      documents: [terms, privacy].map(({ kind, version, action }) => ({
        kind, currentVersion: version, status: 'NotRequired', initialExemptionVersion: null,
        lastAction: { version, action, actedAt: emptyDocumentStatus.serverTime }, changes: [],
      })),
    } }))
    const editions = [
      { kind: 'Terms', title: '利用規約', history: '同意履歴', lastAction: '最終同意：第1版' },
      { kind: 'Privacy', title: 'プライバシーポリシー', history: '確認履歴', lastAction: '最終確認：第1版' },
    ] as const
    for (const { kind, title } of editions) {
      await page.route(`${documentsUrl}/${kind}/versions/1`, route =>
        route.fulfill({ json: documentResponse(kind, 1, `## ${title}の本文`) }))
    }
    const writes: string[] = []
    page.on('request', request => {
      const path = new URL(request.url()).pathname
      if (request.method() === 'POST' && /\/(?:accept|document-actions)$/.test(path)) writes.push(path)
    })

    await page.goto(`${invitationUrl}#token=${fakeToken}`)
    await page.getByRole('textbox', { name: 'ユーザー名' }).fill(userName)
    await page.getByRole('checkbox', { name: combinedConfirmation }).check()
    const identity: TestIdentity = { ...scenario.users.noRole, name: userName, role: 'User', scenarioId: scenario.scenarioId }
    await page.evaluate(user => sessionStorage.setItem('movie-registry-e2e-refresh-user', JSON.stringify(user)), identity)
    await page.getByRole('button', { name: '招待を受ける' }).click()
    await expect(page).toHaveURL(/\/dashboard$/)
    await expect(page.getByRole('heading', { name: userName, exact: true })).toBeVisible()
    await page.getByRole('button', { name: '設定', exact: true }).press('Enter')
    await expect(page).toHaveURL(/\/settings$/)
    const documents = page.getByRole('region', { name: '規約とプライバシー' })
    for (const { title, history, lastAction } of editions) {
      await documents.getByRole('link', { name: title, exact: true }).click()
      await expect(page.getByRole('heading', { name: `${title}の本文` })).toBeVisible()
      await expect(page.getByRole('region', { name: history })).toContainText(lastAction)
      await page.getByRole('link', { name: '設定に戻る' }).click()
      await expect(documents).toBeInViewport()
    }
    expect(accepts).toBe(1)
    expect(writes).toEqual(['/user-api/api/v1/invitations/accept'])
  })
}

function documentResponse(kind: DocumentVersion['kind'], version: number, body: string): DocumentVersion {
  return {
    kind, version, body, changes: '本文を更新しました。',
    publishedAt: '2026-12-19T16:00:00Z',
    effectiveAt: '2026-12-20T15:00:00Z',
    cancelledAt: null,
    requiresAction: true,
  }
}

test('移行に必要な文書だけを確認し、通信障害時は同じ受付で再試行する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  await page.setViewportSize({ width: 360, height: 700 })
  const identity: TestIdentity = { ...scenario.users.noRole, role: 'User', scenarioId: scenario.scenarioId }
  const operations: (string | undefined)[] = []
  const requests: string[] = []
  const privacy = { kind: 'Privacy', version: 2, action: 'Acknowledge' }
  await page.route(previewUrl, route => {
    const request = route.request()
    expect(request.method()).toBe('POST')
    expect(request.postDataJSON()).toEqual({ token: fakeToken })
    return route.fulfill({ json: { kind: 'Migration', requiredActions: [privacy] } })
  })
  const document = documentResponse('Privacy', 2, '## 第2版の本文' + '\n\n本文の段落。'.repeat(30))
  await page.route(`${documentsUrl}/Privacy/versions/2`, route => route.fulfill({ json: document }))
  await page.route(acceptUrl, route => {
    const request = route.request()
    expect(request.method()).toBe('POST')
    expect(request.headers().authorization?.endsWith(':None')).toBe(true)
    expect(request.postDataJSON()).toEqual({ token: fakeToken, actions: [{ ...privacy, confirmed: true }] })
    expect(new URL(request.url()).search).toBe('')
    requests.push('accept')
    operations.push(request.headers()['idempotency-key'])
    return operations.length === 1
      ? route.fulfill({ status: 503, json: { code: 'authorization_unavailable' } })
      : route.fulfill({ json: { ...pendingRegistration, status: 'Active' } })
  })
  await page.route(registrationUrl, route => {
    requests.push('registration')
    return route.fulfill({ json: { ...pendingRegistration, status: operations.length === 1 ? 'NotRegistered' : 'Active' } })
  })
  await page.route(documentStatusUrl, route => route.fulfill({ json: emptyDocumentStatus }))

  await page.goto(`${invitationUrl}#token=${fakeToken}&returnTo=https%3A%2F%2Fexample.invalid`)
  await expect(page).toHaveURL(/\/invite\/accept$/)
  await expect(page.getByLabel('ユーザー名')).toHaveCount(0)
  await expect(page.getByRole('checkbox')).toHaveCount(1)
  const accept = page.getByRole('button', { name: '招待を受ける' })
  await expect(accept).toBeEnabled()
  expect(operations).toHaveLength(0)
  const title = 'プライバシーポリシー（第2版）'
  const openDocument = page.getByRole('button', { name: title })
  const dialog = page.getByRole('dialog', { name: title })
  const close = dialog.getByRole('button', { name: '閉じる' })
  const confirmation = page.getByRole('checkbox', { name: 'プライバシーポリシーを確認しました' })
  await openDocument.focus()
  await page.keyboard.press('Enter')
  await expect(dialog.getByRole('heading', { name: '第2版の本文' })).toBeVisible()
  await expect(dialog.getByText('取消なし')).toBeVisible()
  await expect(close).toBeFocused()
  await page.keyboard.press('Tab')
  const content = dialog.getByRole('region', { name: '文書の内容' })
  await expect(content).toBeFocused()
  expect(await content.evaluate(element => element.scrollWidth)).toBe(await content.evaluate(element => element.clientWidth))
  expect(await content.evaluate(element => element.scrollHeight > element.clientHeight)).toBe(true)
  await page.keyboard.press('Escape')
  await expect(dialog).toHaveCount(0)
  await expect(openDocument).toBeFocused()
  await page.keyboard.press('Space')
  await expect(close).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(dialog).toHaveCount(0)
  await expect(openDocument).toBeFocused()
  await expect(confirmation).not.toBeChecked()
  expect(operations).toHaveLength(0)
  await accept.click()
  await expect(page.getByRole('alert')).toContainText('チェックを入れてください')
  await expect(confirmation).toBeFocused()
  await confirmation.check()
  await openDocument.click()
  await close.click()
  await expect(confirmation).toBeChecked()
  await accept.click()
  await expect(page.getByRole('alert')).toContainText('時間をおいて再試行')
  await page.evaluate(user => sessionStorage.setItem('movie-registry-e2e-refresh-user', JSON.stringify(user)), identity)
  await page.getByRole('button', { name: '登録を再試行' }).click()
  await expect(page).toHaveURL(/\/top$/)
  expect(operations).toHaveLength(2)
  expect(requests.slice(0, 3)).toEqual(['accept', 'registration', 'accept'])
  expect(operations[0]).toBeTruthy()
  expect(operations[1]).toBe(operations[0])
  expect(await page.evaluate((key) => sessionStorage.getItem(key) === null &&
    !JSON.stringify(localStorage).includes('A'.repeat(43)), redirectKey)).toBe(true)
})

test('規約だけが必要な移行招待では規約の同意だけを送信する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  let submitted: unknown
  await page.route(previewUrl, route => route.fulfill({ json: { kind: 'Migration', requiredActions: [terms] } }))
  await page.route(`${documentsUrl}/Terms/versions/1`, route =>
    route.fulfill({ json: documentResponse('Terms', 1, '利用規約の本文') }))
  await page.route(acceptUrl, route => {
    submitted = route.request().postDataJSON()
    return route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } })
  })
  await page.route(registrationUrl, route =>
    route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } }))

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  await expect(page.getByRole('checkbox')).toHaveCount(1)
  await expect(page.getByRole('button', { name: /プライバシーポリシー/ })).toHaveCount(0)
  const confirmation = page.getByRole('checkbox', { name: '利用規約に同意します' })
  await expect(confirmation).not.toBeChecked()
  await confirmation.check()
  await page.getByRole('button', { name: '招待を受ける' }).click()
  await expect(page).toHaveURL(/\/registration-pending$/)
  expect(submitted).toEqual({ token: fakeToken, actions: [{ ...terms, confirmed: true }] })
})

test('新規招待で文書の版が変わったら名前を保持して再確認する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  let termsVersion = 1
  const operations: (string | undefined)[] = []
  await page.route(previewUrl, route => route.fulfill({
    json: { kind: 'New', requiredActions: [{ kind: 'Terms', version: termsVersion, action: 'Agree' }, privacy] },
  }))
  await page.route(`${documentsUrl}/Terms/versions/*`, route =>
    route.fulfill({ json: documentResponse('Terms', termsVersion, '利用規約の本文') }))
  await page.route(`${documentsUrl}/Privacy/versions/1`, route =>
    route.fulfill({ json: documentResponse('Privacy', 1, 'プライバシーポリシーの本文') }))
  await page.route(acceptUrl, route => {
    const request = route.request()
    operations.push(request.headers()['idempotency-key'])
    expect(request.postDataJSON()).toEqual({
      token: fakeToken,
      userName: '利用者',
      actions: [
        { kind: 'Terms', version: termsVersion, action: 'Agree', confirmed: true },
        { ...privacy, confirmed: true },
      ],
    })
    if (termsVersion === 1) {
      termsVersion = 2
      return route.fulfill({ status: 409, json: { code: 'document_actions_changed' } })
    }
    return route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } })
  })
  await page.route(registrationUrl, route =>
    route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } }))

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  const name = page.getByLabel('ユーザー名')
  const confirmation = page.getByRole('checkbox', { name: combinedConfirmation })
  const accept = page.getByRole('button', { name: '招待を受ける' })
  await name.fill('　利用者　')
  await confirmation.check()
  await accept.click()
  await expect(page.getByRole('alert')).toContainText('必要な文書の版または操作が変わりました')
  await page.getByRole('button', { name: '招待内容を再確認' }).click()
  await expect(page.getByText('利用規約（第2版）')).toBeVisible()
  await expect(name).toHaveValue('　利用者　')
  await expect(confirmation).not.toBeChecked()
  expect(operations).toHaveLength(1)
  await confirmation.check()
  await accept.click()
  await expect(page).toHaveURL(/\/registration-pending$/)
  expect(operations[0]).toBeTruthy()
  expect(operations[1]).toBeTruthy()
  expect(operations[1]).not.toBe(operations[0])
})

test('新規招待の名前を検証し、両文書の確認を一度だけ送信する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  let documentAvailable = false
  let accepts = 0
  let finishWrite: () => void = () => {}
  const pendingWrite = new Promise<void>(resolve => { finishWrite = resolve })
  const maximumName = '🎬'.repeat(50)
  await page.route(previewUrl, route => route.fulfill({ json: { kind: 'New', requiredActions: [terms, privacy] } }))
  await page.route(`${documentsUrl}/Terms/versions/1`, route => documentAvailable
    ? route.fulfill({ json: documentResponse('Terms', 1, '利用規約の本文') })
    : route.fulfill({ status: 503 }))
  await page.route(`${documentsUrl}/Privacy/versions/1`, route =>
    route.fulfill({ json: documentResponse('Privacy', 1, 'プライバシーポリシーの本文') }))
  await page.route(acceptUrl, async route => {
    accepts += 1
    expect(route.request().postDataJSON()).toEqual({
      token: fakeToken, userName: maximumName,
      actions: [{ ...terms, confirmed: true }, { ...privacy, confirmed: true }],
    })
    await pendingWrite
    await route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } })
  })
  await page.route(registrationUrl, route =>
    route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } }))

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  const name = page.getByRole('textbox', { name: 'ユーザー名' })
  const confirmation = page.getByRole('checkbox', { name: combinedConfirmation })
  const accept = page.getByRole('button', { name: '招待を受ける' })
  await expect(name).toBeFocused()
  await expect(page.getByRole('alert')).toHaveText('文書を読み込めませんでした。')
  await expect(confirmation).toBeDisabled()
  await expect(accept).toBeDisabled()
  documentAvailable = true
  await page.getByRole('button', { name: '文書を再読み込み' }).click()
  await expect(confirmation).toBeEnabled()
  await expect(confirmation).not.toBeChecked()
  await confirmation.check()

  for (const invalid of ['', '　 ', '映\u0080画', maximumName + '映']) {
    await name.fill(invalid)
    await accept.click()
    await expect(name).toBeFocused()
    await expect(name).toHaveAttribute('aria-invalid', 'true')
    await expect(page.getByRole('alert')).toContainText('1〜100文字')
    expect(accepts).toBe(0)
  }

  await name.fill(`\u3000${maximumName} `)
  await accept.click()
  try {
    await expect(accept).toBeDisabled()
    await expect.poll(() => accepts).toBe(1)
    await accept.evaluate(button => button.closest('form')?.dispatchEvent(new Event('submit', { cancelable: true, bubbles: true })))
  } finally {
    finishWrite()
  }
  await expect(page).toHaveURL(/\/registration-pending$/)
  expect(accepts).toBe(1)
})

test('応答を失った新規登録は再送せず、権限と文書の確認が済んでからダッシュボードに進む', async ({ page, scenario, signIn }) => {
  await page.addInitScript(() => { window.movieRegistryDocumentChecksEnabled = true })
  await signIn(scenario.users.noRole)
  const identity: TestIdentity = { ...scenario.users.noRole, role: 'User', scenarioId: scenario.scenarioId }
  let reads = 0
  let documentReads = 0
  let accepts = 0
  let registrationStatus = 'PendingActivation'
  let documentStatus = 503
  let requiredActions: (typeof terms)[] = [terms]
  await page.route(previewUrl, route => route.fulfill({ json: { kind: 'New', requiredActions: [terms, privacy] } }))
  await page.route(`${documentsUrl}/Terms/versions/1`, route =>
    route.fulfill({ json: documentResponse('Terms', 1, '利用規約の本文') }))
  await page.route(`${documentsUrl}/Privacy/versions/1`, route =>
    route.fulfill({ json: documentResponse('Privacy', 1, 'プライバシーポリシーの本文') }))
  await page.route(acceptUrl, route => {
    accepts += 1
    return route.abort()
  })
  await page.route(registrationUrl, route => {
    reads += 1
    return reads === 1 ? route.fulfill({ status: 503 }) :
      route.fulfill({ json: { ...pendingRegistration, status: registrationStatus } })
  })
  await page.route(documentStatusUrl, route => {
    documentReads += 1
    expect(route.request().headers().authorization?.endsWith(':User')).toBe(true)
    return route.fulfill({ status: documentStatus, json: { ...emptyDocumentStatus, requiredActions } })
  })

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  await page.getByRole('textbox', { name: 'ユーザー名' }).fill('新規利用者')
  await page.getByRole('checkbox', { name: combinedConfirmation }).check()
  const accept = page.getByRole('button', { name: '招待を受ける' })
  await accept.click()
  await expect(page.getByRole('alert')).toBeVisible()
  await expect(page.getByRole('button', { name: '登録結果を確認' })).toBeEnabled()
  await expect(accept).toBeDisabled()
  expect(reads).toBe(1)

  await page.getByRole('button', { name: '登録結果を確認' }).click()
  await expect(page.getByText('登録が完了しました。利用権限の反映を待っています。', { exact: false })).toBeVisible()
  expect(documentReads).toBe(0)
  registrationStatus = 'Active'
  await page.evaluate(user => sessionStorage.setItem('movie-registry-e2e-refresh-user', JSON.stringify(user)), identity)
  await page.getByRole('button', { name: '利用状況を確認' }).click()
  await expect(page.getByRole('alert')).toContainText('時間をおいて再試行')
  await expect(page).toHaveURL(/\/registration-pending$/)
  expect(documentReads).toBe(1)

  documentStatus = 200
  await page.getByRole('button', { name: '利用状況を確認' }).click()
  await expect(page.getByRole('heading', { name: '文書の初回確認が必要です' })).toBeVisible()
  await expect(page.getByRole('button', { name: '利用規約（第1版）' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'ログアウト' })).toBeEnabled()
  await expect(page).toHaveURL(/\/dashboard$/)

  requiredActions = []
  await page.getByRole('button', { name: '対応状況を再確認' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  expect(accepts).toBe(1)
})

test('招待リンクの初期表示や離脱、ログアウトでは受諾しない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  let accepts = 0
  await page.route(previewUrl, route => route.fulfill({ json: { kind: 'Migration', requiredActions: [] } }))
  await page.route(acceptUrl, route => {
    accepts += 1
    return route.abort()
  })
  await page.route(registrationUrl, route => route.fulfill({ json: pendingRegistration }))

  await page.goto(invitationUrl)
  await expect(page.getByText('管理者から届いた招待リンクを開いてください。')).toBeVisible()
  await page.goto(`${invitationUrl}#token=invalid`)
  await expect(page).toHaveURL(/\/invite\/accept$/)
  await expect(page.getByText('招待リンクが無効です。', { exact: false })).toBeVisible()

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  await expect(page.getByText('既存アカウントを引き継ぎます。', { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: '招待を受ける' })).toBeEnabled()
  await page.getByRole('link', { name: '利用状況を確認' }).click()
  await expect(page.getByRole('heading', { name: '過去の申請の本人確認' })).toBeVisible()
  await page.goBack()
  await expect(page.getByRole('button', { name: '招待を受ける' })).toHaveCount(0)

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  await expect(page.getByRole('button', { name: '招待を受ける' })).toBeEnabled()
  await page.getByRole('button', { name: 'ログアウト' }).click()
  await expect(page).toHaveURL(/\/login$/)
  expect(accepts).toBe(0)
})

test('従来の承認待ち申請では手動で送られたメール確認コードが利用できる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  await page.route(registrationUrl, route => route.fulfill({ json: pendingRegistration }))
  const verifyOperations: (string | undefined)[] = []
  await page.route(`**/user-api/api/v1/invitations/${pendingRegistration.invitationId}/verify`, route => {
    const request = route.request()
    verifyOperations.push(request.headers()['idempotency-key'])
    expect(request.postDataJSON()).toEqual({ code: verifyOperations.length === 1 ? 'B'.repeat(21) + 'A' : fakeCode })
    return verifyOperations.length === 1
      ? route.fulfill({ status: 400, json: { code: 'mailbox_code_incorrect' } })
      : route.fulfill({ json: { ...pendingRegistration, mailboxVerified: true } })
  })

  await page.goto('/registration-pending')
  const code = page.getByLabel('メール確認コード')
  await code.fill('B'.repeat(21) + 'A')
  await page.getByRole('button', { name: 'メールを確認' }).click()
  await expect(page.getByRole('alert')).toContainText('メール確認コードが一致しません')
  await code.fill(fakeCode)
  await page.getByRole('button', { name: 'メールを確認' }).click()
  await expect(page.getByText('メール確認が完了しました。管理者の承認をお待ちください。')).toBeVisible()
  expect(verifyOperations[0]).toBeTruthy()
  expect(verifyOperations[1]).not.toBe(verifyOperations[0])
})

test('サインインしたメールアドレスが招待先と異なる場合はアカウントの確認を案内する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.other)
  await page.route(previewUrl, route => route.fulfill({ status: 403, json: { code: 'invitation_email_not_verified' } }))

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  await expect(page.getByRole('alert')).toContainText('招待先と一致する確認済みメールアドレスが必要です')
  await expect(page.getByRole('button', { name: '招待を受ける' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'ログアウト' })).toBeVisible()
})

test('別 UID が申請済みの招待は期限切れや取消と同じ案内を表示する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.other)
  await page.route(previewUrl, route => route.fulfill({ status: 410, json: { code: 'invitation_unavailable' } }))

  await page.goto(`${invitationUrl}#token=${fakeToken}`)
  await expect(page.getByRole('alert')).toContainText('有効期限切れ、取り消し、または別のアカウント')
  await expect(page.getByLabel('本人確認番号')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'ログアウト' })).toBeVisible()
})

test('本人の申請状態では承認待ち、期限切れ、取り消しを区別する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  let status = 'PendingApproval'
  await page.route(registrationUrl, route => route.fulfill({ json: { ...pendingRegistration, status } }))

  await page.goto('/registration-pending')
  await expect(page.getByText('承認待ちの申請があります。', { exact: false })).toBeVisible()
  status = 'Expired'
  await page.getByRole('button', { name: '利用状況を確認' }).click()
  await expect(page.getByText('招待の有効期限が切れました。', { exact: false })).toBeVisible()
  status = 'Revoked'
  await page.getByRole('button', { name: '利用状況を確認' }).click()
  await expect(page.getByText('招待は取り消されました。', { exact: false })).toBeVisible()
  await expect(page.getByLabel('メール確認コード')).toHaveCount(0)
})

test('登録後の同期待ちと障害から復帰し、Claims を更新して通常画面に進む', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  const approvedIdentity: TestIdentity = { ...scenario.users.noRole, role: 'User', scenarioId: scenario.scenarioId }
  let status = 'PendingActivation'
  let reads = 0
  let writes = 0

  await page.route('**/user-api/api/v1/invitations/**', route => {
    writes += 1
    return route.abort()
  })
  await page.route(registrationUrl, route => {
    reads += 1
    return status === 'Unavailable'
      ? route.fulfill({ status: 503, json: { code: 'authorization_unavailable' } })
      : route.fulfill({ json: { ...pendingRegistration, status } })
  })

  await page.goto('/registration-pending')
  await expect(page.getByText('登録が完了しました。利用権限の反映を待っています。', { exact: false })).toBeVisible()
  expect(reads).toBe(1)
  const refresh = page.getByRole('button', { name: '利用状況を確認' })

  status = 'Unavailable'
  await refresh.click()
  await expect(page.getByRole('alert')).toContainText('時間をおいて再試行')
  expect(reads).toBe(2)

  status = 'Active'
  await page.evaluate(() => sessionStorage.setItem('movie-registry-e2e-refresh-user', 'null'))
  await refresh.click()
  await expect(page.getByRole('alert')).toContainText('利用権限を更新できませんでした')
  await expect(page).toHaveURL(/\/registration-pending$/)
  expect(reads).toBe(3)

  await page.evaluate(identity => sessionStorage.setItem('movie-registry-e2e-refresh-user', JSON.stringify(identity)), approvedIdentity)
  await refresh.click()
  await expect(page).toHaveURL(/\/top$/)
  expect(reads).toBe(5)
  expect(writes).toBe(0)
})

test.describe('モバイルのリダイレクト復帰', () => {
  const { viewport, deviceScaleFactor, isMobile, hasTouch, userAgent } = devices['iPhone 13']
  test.use({ viewport, deviceScaleFactor, isMobile, hasTouch, userAgent })

  test('ログイン前の URL から消し、別ページを経由した復帰でストレージを削除する', async ({ context, page, scenario }) => {
    await context.addCookies([{ name: 'e2e-scenario', value: scenario.scenarioId, url: 'http://127.0.0.1' }])
    const identity: TestIdentity = { ...scenario.users.noRole, scenarioId: scenario.scenarioId }
    await page.addInitScript(({ user, key }) => {
      if (location.pathname === '/invite/accept') {
        sessionStorage.setItem('movie-registry-e2e-login-user', JSON.stringify(user))
      } else if (location.pathname === '/login' && sessionStorage.getItem(key)) {
        sessionStorage.setItem('e2e-invitation-return-observed', 'true')
      }
    }, { user: identity, key: redirectKey })
    let outboundTokenInUrl = false
    page.on('request', request => {
      if (request.url().includes(fakeToken) || request.headers().referer?.includes(fakeToken)) outboundTokenInUrl = true
    })
    await page.route(previewUrl, route => route.fulfill({ json: { kind: 'Migration', requiredActions: [] } }))
    let accepts = 0
    await page.route(acceptUrl, route => {
      accepts += 1
      expect(route.request().postDataJSON()).toEqual({ token: fakeToken, actions: [] })
      return route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } })
    })
    await page.route(registrationUrl, route =>
      route.fulfill({ json: { ...pendingRegistration, status: 'PendingActivation' } }))

    await page.goto(`${invitationUrl}#token=${fakeToken}`)
    await expect(page).toHaveURL(/\/login$/)
    expect(await page.evaluate(key => sessionStorage.getItem(key), redirectKey)).toBeNull()
    await page.getByRole('button', { name: 'Sign in with Google' }).click()
    const accept = page.getByRole('button', { name: '招待を受ける' })
    await expect(accept).toBeEnabled()
    expect(accepts).toBe(0)
    await expect(page.getByRole('checkbox')).toHaveCount(0)
    await accept.click()
    await expect(page).toHaveURL(/\/registration-pending$/)
    expect(accepts).toBe(1)
    expect(await page.evaluate(key => sessionStorage.getItem(key) === null &&
      sessionStorage.getItem('e2e-invitation-return-observed') === 'true', redirectKey)).toBe(true)
    await expect(page.getByText('登録が完了しました。', { exact: false })).toBeVisible()
    expect(outboundTokenInUrl).toBe(false)
  })
})
