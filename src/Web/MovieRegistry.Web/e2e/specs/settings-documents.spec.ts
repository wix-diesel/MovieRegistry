import type { DocumentVersion, UserDocumentStatus } from '../../src/models/document'
import { expect, test } from '../support/fixtures'

test.use({ viewport: { width: 360, height: 640 }, isMobile: true, hasTouch: true, timezoneId: 'America/Los_Angeles' })

const statusUrl = '**/user-api/api/v1/users/me/documents'
const versionsUrl = '**/user-api/api/v1/documents'
const actedAt = '2026-12-17T15:30:00Z'
const effectiveAt = '2026-12-22T15:00:00Z'

function versionResponse(kind: DocumentVersion['kind'], version: number): DocumentVersion {
  return {
    kind, version, effectiveAt: kind === 'Privacy' && version === 2 ? '2026-12-17T00:00:00Z' : effectiveAt,
    body: kind === 'Terms' ? '## 利用規約の本文' : '## プライバシーポリシーの本文',
    changes: '説明を更新しました。',
    publishedAt: '2026-12-16T01:00:00Z',
    cancelledAt: null,
    requiresAction: kind === 'Terms' || version === 2,
  }
}

function documentStatus(privacyVersion: number): UserDocumentStatus {
  return {
    serverTime: '2026-12-23T12:00:00Z',
    nextEffectiveAt: null,
    requiredActions: [],
    documents: [
      {
        kind: 'Terms', status: 'NotRequired', currentVersion: 1,
        lastAction: null, initialExemptionVersion: 1, changes: [],
      },
      {
        kind: 'Privacy', status: 'NotRequired', currentVersion: privacyVersion,
        lastAction: { version: 2, action: 'Acknowledge', actedAt }, initialExemptionVersion: null, changes: [],
      },
    ],
  }
}

test('スマホで両方の現行版を読み、設定に戻る操作で元のスクロール位置に復帰する', async ({ page, signIn }) => {
  await signIn()
  let privacyVersion = 2
  await page.route(statusUrl, route => route.fulfill({ json: documentStatus(privacyVersion) }))
  await page.route(`${versionsUrl}/Terms/versions/1`, route => route.fulfill({ json: versionResponse('Terms', 1) }))
  for (const version of [2, 3]) {
    await page.route(`${versionsUrl}/Privacy/versions/${version}`, route =>
      route.fulfill({ json: versionResponse('Privacy', version) }))
  }
  const writes: string[] = []
  page.on('request', request => {
    if (new URL(request.url()).pathname.startsWith('/user-api/') &&
        !['GET', 'HEAD'].includes(request.method())) writes.push(request.url())
  })

  await page.goto('/settings')
  const documents = page.getByRole('region', { name: '規約とプライバシー' })
  const terms = documents.getByRole('link', { name: '利用規約' })
  const privacy = documents.getByRole('link', { name: 'プライバシーポリシー' })
  await terms.scrollIntoViewIfNeeded()
  const termsOffset = await page.evaluate(() => window.scrollY)
  expect(termsOffset).toBeGreaterThan(0)
  await terms.tap()
  await expect(page).toHaveURL(/\/settings\/terms$/)
  const currentTerms = page.getByRole('article', { name: '現行版（第1版）' })
  await expect(currentTerms.getByRole('heading', { name: '利用規約の本文' })).toBeVisible()
  await expect(currentTerms.getByText('施行日時')).toBeVisible()
  await expect(currentTerms.locator(`time[datetime="${new Date(effectiveAt).toISOString()}"]`))
    .toHaveText('2026年12月23日 0:00:00（日本時間）')
  await expect(page.getByRole('region', { name: '同意履歴' })).toContainText('初版免除：第1版')
  await page.goBack()
  await expect(page).toHaveURL(/\/settings$/)
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBe(termsOffset)

  const history = page.getByRole('region', { name: '確認履歴' })
  await privacy.scrollIntoViewIfNeeded()
  const privacyOffset = await page.evaluate(() => window.scrollY)
  expect(privacyOffset).toBeGreaterThan(0)
  await privacy.tap()
  await expect(page).toHaveURL(/\/settings\/privacy$/)
  await expect(page.getByRole('heading', { name: '現行版（第2版）' })).toBeVisible()
  await expect(history).toContainText('最終確認：第2版')
  await expect(history.locator('time')).toHaveText('2026年12月18日 0:30:00（日本時間）')
  await page.getByRole('link', { name: '設定に戻る' }).tap()
  await expect(page).toHaveURL(/\/settings$/)
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBe(privacyOffset)

  privacyVersion = 3
  await privacy.tap()
  await expect(page.getByRole('heading', { name: '現行版（第3版）' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'プライバシーポリシーの本文' })).toBeVisible()
  await expect(history).toContainText('最終確認：第2版')
  await expect(history.locator('time')).toHaveAttribute('datetime', new Date(actedAt).toISOString())
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
  expect(writes).toEqual([])
})

test('設定の文書に直接アクセスし、取得失敗から再試行して履歴なしを表示する', async ({ page, signIn }) => {
  await signIn()
  let unavailable = true
  const status = documentStatus(2)
  status.documents[0] = { ...status.documents[0], initialExemptionVersion: null, status: 'Required' }
  status.requiredActions = [{ kind: 'Terms', version: 1, action: 'Agree' }]
  await page.route(statusUrl, route => unavailable
    ? route.fulfill({ status: 503 })
    : route.fulfill({ json: status }))
  await page.route(`${versionsUrl}/Terms/versions/1`, route => route.fulfill({ json: versionResponse('Terms', 1) }))

  await page.goto('/settings/terms')
  await expect(page.getByRole('alert')).toHaveText('文書の対応状況を読み込めませんでした。')
  unavailable = false
  await page.getByRole('button', { name: '再読み込み' }).tap()
  await expect(page.getByText('同意履歴はありません。')).toBeVisible()
  await expect(page.getByRole('heading', { name: '利用規約の本文' })).toBeVisible()
  await page.getByRole('link', { name: '設定に戻る' }).tap()
  await expect(page).toHaveURL(/\/settings#settings-documents$/)
  await expect(page.getByRole('region', { name: '規約とプライバシー' })).toBeInViewport()
})
