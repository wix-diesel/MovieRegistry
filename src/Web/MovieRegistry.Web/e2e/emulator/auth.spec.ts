import type { Page } from '@playwright/test'
import { expect, test } from '../support/fixtures'
import type { TestUser } from '../support/types'
import { emulatorUrl, projectId } from './settings'

const authModule = '/e2e/emulator/firebaseAuth.ts'

test.use({ scenarioHost: 'http://127.0.0.1:5200' })

async function signIn(page: Page, user: TestUser) {
  await page.goto('/login')
  await expect(page.getByRole('button', { name: 'Sign in with Google' })).toBeEnabled()
  const subject = crypto.randomUUID()
  const providerToken = JSON.stringify({ sub: subject, email: `${subject}@example.test`, email_verified: true })
  const fixture = await fetch(`${emulatorUrl}/identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key=${projectId}`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({
      requestUri: 'http://127.0.0.1:5176',
      postBody: new URLSearchParams({ providerId: 'google.com', id_token: providerToken }).toString(),
      returnSecureToken: true,
    }),
  })
  expect(fixture.status).toBe(200)
  const { localId } = await fixture.json() as { localId: string }
  const result = await fetch(`${emulatorUrl}/identitytoolkit.googleapis.com/v1/projects/${projectId}/accounts:update`, {
    method: 'POST',
    headers: { authorization: 'Bearer owner', 'content-type': 'application/json' },
    body: JSON.stringify({
      localId,
      customAttributes: JSON.stringify({ app_user_id: user.id, role: user.role, claims_version: 1 }),
    }),
  })
  expect(result.status).toBe(200)
  await page.evaluate(async ({ module, token }) => {
    const { signInFixture } = await import(module) as typeof import('./firebaseAuth')
    await signInFixture(token)
  }, { module: authModule, token: providerToken })
}

test('別タブへログインとログアウトが伝播し、別 UID の映画評価とメモを表示しない', async ({
  context, page, scenario,
}) => {
  await context.route('**/user-api/api/v1/users/me', route => route.fulfill({ status: 503 }))
  await context.addCookies([{ name: 'e2e-scenario', value: scenario.scenarioId, url: 'http://127.0.0.1' }])
  const movie = `/movies/${scenario.movieId}`
  const secondTab = await context.newPage()
  await secondTab.goto('/login')
  await expect(secondTab.getByRole('button', { name: 'Sign in with Google' })).toBeEnabled()

  await signIn(page, scenario.users.reader)
  await expect(secondTab).toHaveURL(/\/top$/)
  await secondTab.goto(movie)
  await expect(secondTab.getByRole('heading', { name: 'E2E作品 001', exact: true })).toBeVisible()
  await page.goto(movie)
  const score = secondTab.getByRole('button', { name: 'スコア 8', exact: true })
  await score.click()
  await expect(secondTab.getByText('評価を保存しました。', { exact: true })).toBeVisible()
  const memo = secondTab.getByRole('textbox', { name: 'メモ', exact: true })
  await memo.fill('最初の UID のメモ')
  await secondTab.getByRole('button', { name: '保存する', exact: true }).click()
  await expect(secondTab.getByText('メモを保存しました。', { exact: true })).toBeVisible()

  await secondTab.reload()
  await expect(score).toHaveAttribute('aria-pressed', 'true')
  await expect(memo).toHaveValue('最初の UID のメモ')
  await page.getByRole('button', { name: /^アカウント/ }).click()
  await page.getByRole('button', { name: 'ログアウト', exact: true }).click()
  await expect(secondTab).toHaveURL(/\/login$/)
  await expect(memo).toHaveCount(0)

  await signIn(page, scenario.users.other)
  await expect(secondTab).toHaveURL(movie)
  await expect(score).toHaveAttribute('aria-pressed', 'false')
  await expect(memo).toHaveValue('')
})

test('signs in by password and restores the Firebase session after reload', async ({ context, page, scenario }) => {
  const email = `${crypto.randomUUID()}@example.test`
  const password = crypto.randomUUID()
  const authApi = `${emulatorUrl}/identitytoolkit.googleapis.com/v1`
  const created = await fetch(`${authApi}/accounts:signUp?key=${projectId}`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ email, password }),
  })
  expect(created.status).toBe(200)
  const { localId } = await created.json() as { localId: string }
  const updated = await fetch(`${authApi}/projects/${projectId}/accounts:update`, {
    method: 'POST',
    headers: { authorization: 'Bearer owner', 'content-type': 'application/json' },
    body: JSON.stringify({
      localId, emailVerified: true,
      customAttributes: JSON.stringify({
        app_user_id: scenario.users.reader.id, role: scenario.users.reader.role, claims_version: 1,
      }),
    }),
  })
  expect(updated.status).toBe(200)

  await context.route('**/user-api/api/v1/users/me', route => route.fulfill({ status: 503 }))
  await context.addCookies([{ name: 'e2e-scenario', value: scenario.scenarioId, url: 'http://127.0.0.1' }])
  await page.goto('/login')
  const submit = page.getByRole('button', { name: 'ログイン', exact: true })
  await page.getByLabel('メールアドレス').fill(email)
  await page.getByLabel('パスワード').fill(crypto.randomUUID())
  await submit.click()
  await expect(page.getByRole('alert')).toHaveText('サインインできませんでした。入力内容を確認して再度お試しください。')
  await page.getByLabel('パスワード').fill(password)
  await submit.click()
  await expect(page).toHaveURL(/\/top$/)

  await page.goto(`/movies/${scenario.movieId}`)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'E2E作品 001', exact: true })).toBeVisible()
  await page.getByRole('button', { name: /^アカウント/ }).click()
  await page.getByRole('button', { name: 'ログアウト', exact: true }).click()
  await expect(page).toHaveURL(/\/login$/)
})
