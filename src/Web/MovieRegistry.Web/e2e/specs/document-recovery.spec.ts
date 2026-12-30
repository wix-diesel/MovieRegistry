import type { Page, Route } from '@playwright/test'
import type { DocumentVersion, RequiredDocumentAction, UserDocumentStatus } from '../../src/models/document'
import { expect, test } from '../support/fixtures'

const registrationUrl = '**/user-api/api/v1/users/me/registration'
const statusUrl = '**/user-api/api/v1/users/me/documents'
const actionUrl = '**/user-api/api/v1/users/me/document-actions'
const terms = { kind: 'Terms', version: 2, action: 'Agree' } as const
const privacy = { kind: 'Privacy', version: 2, action: 'Acknowledge' } as const
const baseTime = '2026-12-23T12:00:00Z'

function status(requiredActions: RequiredDocumentAction[]): UserDocumentStatus {
  return {
    serverTime: baseTime, nextEffectiveAt: null, requiredActions,
    documents: [terms, privacy].map(({ kind, version }) => {
      const required = requiredActions.find(action => action.kind === kind)
      return {
        kind, currentVersion: required?.version ?? version, initialExemptionVersion: required ? null : 1, lastAction: null,
        status: required ? 'Required' : 'NotRequired',
        changes: required ? [{ version: required.version, changes: `第${required.version}版の変更内容です。` }] : [],
      }
    }),
  }
}

async function mockChecks(page: Page, read: () => UserDocumentStatus) {
  await page.addInitScript(() => { window.movieRegistryDocumentChecksEnabled = true })
  await page.route(registrationUrl, route => route.fulfill({
    json: { status: 'Active', invitationId: null, mailboxVerified: false },
  }))
  await page.route(statusUrl, route => route.fulfill({ json: read() }))
  await page.route('**/user-api/api/v1/documents/*/versions/*', route => {
    const kind: DocumentVersion['kind'] = route.request().url().includes('/Terms/') ? 'Terms' : 'Privacy'
    const version = Number(new URL(route.request().url()).pathname.split('/').at(-1))
    return route.fulfill({ json: {
      kind, version, body: `# 第${version}版の文書本文`, changes: '文書を更新しました。',
      publishedAt: baseTime, effectiveAt: baseTime, requiresAction: true, cancelledAt: null,
    } satisfies DocumentVersion })
  })
}

const unavailable = (route: Route) => route.fulfill({ status: 503, json: { code: 'documents_unavailable' } })

test('ログイン後に未対応版の確認画面へ進み、更新版は次のログインで再確認する', async ({ browser, page, signIn }) => {
  await signIn()
  const initialTerms = { ...terms, version: 1 }
  const initialPrivacy = { ...privacy, version: 1 }
  let actions: RequiredDocumentAction[] = [initialTerms, initialPrivacy]
  await mockChecks(page, () => status(actions))
  const submissions: unknown[] = []
  await page.route(actionUrl, route => {
    submissions.push(route.request().postDataJSON())
    actions = []
    return route.fulfill({ json: { actions: [] } })
  })

  await page.goto('/login')
  await expect(page).toHaveURL(/\/document-actions$/)
  await expect(page.getByRole('heading', { name: '文書の初回確認が必要です' })).toBeVisible()
  await page.getByRole('checkbox', { name: '利用規約に同意し、プライバシーポリシーを確認しました' }).check()
  await page.getByRole('button', { name: '確認を完了' }).click()
  await expect(page).toHaveURL(/\/top$/)

  actions = [terms]
  const nextContext = await browser.newContext()
  await signIn(undefined, nextContext)
  const nextPage = await nextContext.newPage()
  await mockChecks(nextPage, () => status(actions))
  await nextPage.goto('/login')
  await expect(nextPage).toHaveURL(/\/document-actions$/)
  await expect(nextPage.getByRole('heading', { name: '文書の再確認が必要です' })).toBeVisible()
  await expect(nextPage.getByRole('button', { name: '利用規約（第2版）' })).toBeVisible()
  await expect(nextPage.getByRole('checkbox', { name: '利用規約に同意します' })).toBeVisible()
  expect(submissions).toEqual([{
    actions: [{ ...initialTerms, confirmed: true }, { ...initialPrivacy, confirmed: true }],
  }])
  await nextContext.close()
})

test('重要なお知らせの既読と配信停止にかかわらず施行済みの利用規約を提示する', async ({ page, signIn }) => {
  await signIn()
  let enacted = false
  let announcementUnavailable = false
  const configuredBase = process.env.VITE_ANNOUNCEMENTS_BASE_URL || '/announcement-content'
  const base = new URL(configuredBase.replace(/\/+$/, '') + '/', 'http://127.0.0.1:5175')
  const revisionLink = 'http://127.0.0.1:5175/documents/terms/2'
  await mockChecks(page, () => status(enacted ? [terms] : []))
  await page.route(base.href + 'index.json', route => route.fulfill(announcementUnavailable
    ? { status: 503 }
    : { json: [{
      id: 'terms-v2', title: '利用規約第2版のご案内', publishedAt: '2025-12-23T12:00:00Z', category: 'general',
      important: true, file: 'articles/terms-v2.md',
    }] }))
  await page.route(new URL('articles/terms-v2.md', base).href, route => route.fulfill({
    body: `[利用規約第2版の全文](${revisionLink})\n\n施行後に同意をお願いします。`,
    contentType: 'text/markdown',
  }))

  await page.goto('/announcements')
  const news = page.getByRole('region', { name: '最新のお知らせ' })
  await expect(news.getByText('重要', { exact: true })).toBeVisible()
  await expect(news.getByText('未読', { exact: true })).toBeVisible()
  await news.getByRole('link', { name: /利用規約第2版のご案内/ }).click()
  await expect(page.getByRole('link', { name: '利用規約第2版の全文' })).toHaveAttribute('href', revisionLink)
  await page.getByRole('link', { name: 'お知らせ一覧へ' }).click()
  await expect(news.getByText('未読', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('dialog', { name: '文書の再確認が必要です' })).toHaveCount(0)

  announcementUnavailable = true
  await page.reload()
  await expect(page.getByRole('alert')).toContainText('お知らせを読み込めませんでした。')
  enacted = true
  await page.goto('/movies')
  const dialog = page.getByRole('dialog', { name: '文書の再確認が必要です' })
  await expect(dialog.getByRole('checkbox', { name: '利用規約に同意します' })).toBeVisible()
})

test('直リンクを文書確認まで保留し、設定の文書から戻って不足分だけを送信する', async ({ page, signIn }) => {
  await signIn()
  let actions: RequiredDocumentAction[] = [terms, privacy]
  await mockChecks(page, () => status(actions))
  const normalRequests: string[] = []
  page.on('request', request => {
    const path = new URL(request.url()).pathname
    if (path === '/user-api/api/v1/users/me' || path === '/api/v1/movies') normalRequests.push(path)
  })
  const submissions: unknown[] = []
  await page.route(actionUrl, route => {
    submissions.push(route.request().postDataJSON())
    if (submissions.length === 1) {
      actions = [privacy]
      return route.fulfill({ status: 409, json: { code: 'document_actions_changed' } })
    }
    actions = []
    return route.abort()
  })
  await page.goto('/settings/terms')
  await expect(page.getByRole('heading', { name: '第2版の文書本文' })).toBeVisible()
  await page.getByRole('link', { name: '設定に戻る' }).click()
  const dialog = page.getByRole('dialog', { name: '文書の再確認が必要です' })
  await expect(dialog).toBeVisible()
  expect(normalRequests).toEqual([])
  await expect(dialog.getByRole('heading', { name: '利用規約の変更点' })).toBeVisible()
  await expect(dialog.getByRole('textbox')).toHaveCount(0)
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: '確認を完了' }).evaluate(button => {
    button.closest('form')?.requestSubmit()
    button.closest('form')?.requestSubmit()
  })
  await expect(dialog.getByRole('alert')).toContainText('必要な文書の版または操作が変わりました')
  await expect(dialog.getByRole('checkbox')).not.toBeChecked()
  await dialog.getByRole('checkbox', { name: 'プライバシーポリシーを確認しました' }).check()
  await dialog.getByRole('button', { name: '確認を完了' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page).toHaveURL(/\/settings#settings-documents$/)
  expect(submissions).toEqual([
    { actions: [{ ...terms, confirmed: true }, { ...privacy, confirmed: true }] },
    { actions: [{ ...privacy, confirmed: true }] },
  ])
})

test('通常の403を区別し、文書拒否から映画の入力とフォーカスを復元する', async ({ page, context, scenario }) => {
  await context.addCookies([{ name: 'e2e-scenario', value: scenario.scenarioId, url: 'http://127.0.0.1' }])
  await page.goto('/login')
  await page.evaluate(identity => localStorage.setItem('movie-registry-e2e-user', JSON.stringify(identity)),
    { ...scenario.users.writer, scenarioId: scenario.scenarioId })
  let actions: RequiredDocumentAction[] = []
  await mockChecks(page, () => status(actions))
  let writes = 0
  await page.route(`**/api/v1/movies/${scenario.movieId}`, async route => {
    if (route.request().method() !== 'PATCH') return route.continue()
    writes += 1
    if (writes === 1) return route.fulfill({ status: 403, json: { code: 'denied' } })
    actions = [terms]
    return route.fulfill({ status: 403, json: { code: 'document_action_required' } })
  })
  await page.route(actionUrl, route => {
    actions = []
    return route.fulfill({ json: { actions: [] } })
  })
  await page.goto(`/movies/${scenario.movieId}/edit`)
  const title = page.getByLabel('邦題', { exact: true })
  const save = page.getByRole('button', { name: '変更を保存' })
  await title.fill('未保存の邦題')
  await save.click()
  await expect(page.getByRole('alert')).toHaveText('この操作を行う権限がありません。')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await title.focus()
  await save.evaluate(button => { if (button instanceof HTMLButtonElement) button.click() })

  const dialog = page.getByRole('dialog', { name: '文書の再確認が必要です' })
  await expect(dialog.getByText(/^未保存の変更があります/)).toBeVisible()
  await expect(title).toHaveValue('未保存の邦題')
  page.once('dialog', async prompt => {
    expect(prompt.message()).toContain('未保存の変更を破棄')
    await prompt.dismiss()
  })
  await dialog.getByRole('button', { name: 'ログアウト' }).click()
  await expect(dialog).toBeVisible()
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: '確認を完了' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(title).toBeFocused()
  await expect(title).toHaveValue('未保存の邦題')
  await expect(page.getByText('未保存の変更があります', { exact: true })).toBeVisible()
  expect(writes).toBe(2)

  await save.click()
  await expect(dialog).toBeVisible()
  page.once('dialog', async prompt => {
    expect(prompt.message()).toContain('未保存の変更を破棄')
    await prompt.accept()
  })
  await dialog.getByRole('button', { name: 'ログアウト' }).click()
  await expect(page).toHaveURL(/\/login$/)
  await expect(title).toHaveCount(0)
  expect(writes).toBe(3)
})

test('別タブでの完了通知を受けてサーバーを再確認し、無効な復帰先はダッシュボードへ戻る', async ({ context, page, signIn }) => {
  await signIn()
  const other = await context.newPage()
  let actions: RequiredDocumentAction[] = [terms]
  let reads = 0
  await mockChecks(other, () => { reads += 1; return status(actions) })
  await mockChecks(page, () => status(actions))
  await page.route(actionUrl, route => {
    actions = []
    return route.fulfill({ json: { actions: [] } })
  })
  await other.goto('/存在しない画面')
  await page.goto('/movies')
  const title = '文書の再確認が必要です'
  await expect(other.getByRole('dialog', { name: title })).toBeVisible()
  const dialog = page.getByRole('dialog', { name: title })
  const before = reads
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: '確認を完了' }).click()
  await expect(other).toHaveURL(/\/dashboard$/)
  expect(reads).toBeGreaterThan(before)
  await expect(dialog).toHaveCount(0)
})

test('施行をまたいだ下書きを別端末での確認後に復元し、利用者が保存するまで再送しない', async ({
  browser, page, scenario, signIn,
}) => {
  await signIn(scenario.users.writer)
  const otherContext = await browser.newContext({ baseURL: 'http://127.0.0.1:5175' })
  try {
    await otherContext.route('https://**/*', route => route.abort())
    await signIn(scenario.users.writer, otherContext)
    const other = await otherContext.newPage()
    const effectiveAt = '2026-12-23T12:01:00Z'
    let enforced = false
    let completed = false
    let writes = 0
    const statusAt = (): UserDocumentStatus => ({
      ...status(enforced && !completed ? [terms] : []),
      serverTime: enforced ? effectiveAt : baseTime,
      nextEffectiveAt: enforced ? null : effectiveAt,
    })
    await mockChecks(page, statusAt)
    await mockChecks(other, statusAt)
    await page.route(`**/api/v1/movies/${scenario.movieId}`, route => {
      if (route.request().method() !== 'PATCH') return route.continue()
      writes += 1
      if (enforced && !completed) return route.fulfill({ status: 403, json: { code: 'document_action_required' } })
      return route.continue()
    })
    await other.route(actionUrl, route => {
      expect(route.request().postDataJSON()).toEqual({ actions: [{ ...terms, confirmed: true }] })
      completed = true
      return route.fulfill({ json: { actions: [{ ...terms, actedAt: effectiveAt }] } })
    })

    await page.goto(`/movies/${scenario.movieId}/edit`)
    const title = page.getByLabel('邦題', { exact: true })
    await title.fill('施行前に入力した邦題')
    enforced = true
    await page.getByRole('button', { name: '変更を保存' }).click()
    const dialog = page.getByRole('dialog', { name: '文書の再確認が必要です' })
    await expect(dialog).toBeVisible()
    await expect(dialog.getByRole('checkbox', { name: '利用規約に同意します' })).toBeVisible()
    await expect(dialog.getByRole('checkbox', { name: 'プライバシーポリシーを確認しました' })).toHaveCount(0)

    await other.goto('/movies')
    const otherDialog = other.getByRole('dialog', { name: '文書の再確認が必要です' })
    await otherDialog.getByRole('checkbox', { name: '利用規約に同意します' }).check()
    await otherDialog.getByRole('button', { name: '確認を完了' }).click()
    await expect(otherDialog).toHaveCount(0)
    await page.evaluate(() => window.dispatchEvent(new Event('focus')))
    await expect(dialog).toHaveCount(0)
    await expect(title).toHaveValue('施行前に入力した邦題')
    expect(writes).toBe(1)

    await page.getByRole('button', { name: '変更を保存' }).click()
    await expect(page).toHaveURL(new RegExp(`/movies/${scenario.movieId}$`))
    await expect(page.getByRole('heading', { name: '施行前に入力した邦題' })).toBeVisible()
    expect(writes).toBe(2)
  } finally {
    await otherContext.close()
  }
})

test('人物の基本情報だけを編集中に文書判定が失敗しても入力が残る', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await mockChecks(page, () => status([]))
  let statusAvailable = true
  await page.route(statusUrl, route => statusAvailable ? route.fulfill({ json: status([]) }) : unavailable(route))
  const editorPath = `/persons/${scenario.personId}/edit`
  await page.goto(editorPath)
  const name = page.getByLabel('日本語名', { exact: true })
  await name.fill('未保存の日本語名')

  statusAvailable = false
  await page.evaluate(() => window.dispatchEvent(new Event('focus')))
  const dialog = page.getByRole('dialog', { name: '文書の対応状況を確認' })
  await expect(dialog.getByRole('alert')).toContainText('文書の対応状況を確認できませんでした')
  await expect(dialog.getByText(/^未保存の変更があります/)).toBeVisible()
  const link = dialog.getByRole('link', { name: '利用規約' })
  await expect(link).toHaveAttribute('target', '_blank')
  const [documentTab] = await Promise.all([page.waitForEvent('popup'), link.click()])
  await documentTab.waitForURL('**/settings/terms')
  await documentTab.close()
  await expect(page).toHaveURL(new RegExp(editorPath + '$'))
  await expect(name).toHaveValue('未保存の日本語名')

  const logoutPrompt = page.waitForEvent('dialog')
  const clickLogout = dialog.getByRole('button', { name: 'ログアウト' }).click()
  const prompt = await logoutPrompt
  expect(prompt.message()).toContain('未保存の変更を破棄')
  await prompt.dismiss()
  await clickLogout

  statusAvailable = true
  await dialog.getByRole('button', { name: '再試行' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(name).toHaveValue('未保存の日本語名')
  await expect(name).toBeFocused()
})

test('直リンクの状態照会と文書送信の503から復帰し、停止中は文書操作を提示しない', async ({ page, signIn }) => {
  await signIn()
  await mockChecks(page, () => status([terms]))
  let serviceReady = false
  let suspended = false
  await page.route(registrationUrl, route => route.fulfill({
    json: { status: suspended ? 'Suspended' : 'Active', invitationId: null, mailboxVerified: false },
  }))
  await page.route(statusUrl, route => serviceReady ? route.fulfill({ json: status([terms]) }) : unavailable(route))
  let submissions = 0
  await page.route(actionUrl, route => {
    submissions += 1
    return route.fulfill({ status: 503, json: { code: 'document_actions_unavailable' } })
  })
  const profileRequests: string[] = []
  page.on('request', request => {
    if (new URL(request.url()).pathname === '/user-api/api/v1/users/me') profileRequests.push(request.url())
  })

  await page.goto('/movies')
  await expect(page.getByRole('alert')).toContainText('文書の対応状況を確認できませんでした')
  serviceReady = true
  await page.getByRole('button', { name: '再試行' }).click()
  const dialog = page.getByRole('dialog', { name: '文書の再確認が必要です' })
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: '確認を完了' }).click()
  await expect(dialog.getByRole('alert')).toContainText('時間をおいて再試行')
  expect(submissions).toBe(1)

  suspended = true
  await dialog.getByRole('button', { name: '対応状況を再確認' }).click()
  await expect(page.getByRole('dialog', { name: 'アカウントを利用できません' })).toBeVisible()
  await expect(page.getByRole('button', { name: '確認を完了' })).toHaveCount(0)
  expect(profileRequests).toEqual([])
})

test('旧承認後の登録済みアカウントは名前を入力せず初版を確認できる', async ({ page, signIn }) => {
  await signIn()
  let actions: RequiredDocumentAction[] = [{ ...terms, version: 1 }]
  await mockChecks(page, () => status(actions))
  await page.route(actionUrl, route => {
    expect(route.request().postDataJSON()).toEqual({ actions: [{ ...terms, version: 1, confirmed: true }] })
    actions = []
    return route.fulfill({ json: { actions: [] } })
  })

  await page.goto('/registration-pending')
  const dialog = page.getByRole('dialog', { name: '文書の初回確認が必要です' })
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('textbox')).toHaveCount(0)
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: '確認を完了' }).click()
  await expect(page).toHaveURL(/\/top$/)
  await expect(dialog).toHaveCount(0)
})
