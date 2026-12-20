import type { Page } from '@playwright/test'
import { test, expect } from '../support/fixtures'

test.use({ friendsEnabled: true })

const settings = '/settings/friends'
const secret = '本人だけが読める感想'
const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true })

async function getCode(page: Page) {
  await page.goto(settings)
  const code = page.locator('code')
  await expect(code).toHaveText(/^[0-9A-F]{16}$/)
  return code.innerText()
}

async function register(page: Page, code: string, mutual: boolean) {
  await page.getByLabel('相手のフレンドコード').fill(code)
  await button(page, 'コードを登録').click()
  await expect(page.getByText(mutual ? 'フレンドになりました。' : 'コードを登録しました。相手も登録するとフレンドになります。')).toBeVisible()
}

async function consent(owner: Page, enabled: boolean) {
  await owner.goto(settings)
  if (enabled) {
    await button(owner, '共有を開始').click()
    await button(owner, '同意して共有する').click()
  } else {
    await button(owner, '共有を停止').click()
  }
  await expect(button(owner, enabled ? '共有を停止' : '共有を開始')).toBeVisible()
}

async function checkOwners(page: Page, movieId: number, displayName?: string) {
  const result = page.waitForResponse(response => response.url().endsWith(`/movies/${movieId}/friend-owners`))
  await page.goto(`/movies/${movieId}`)
  const response = await result
  expect(response.status()).toBe(200)
  expect(await response.json()).toEqual(displayName ? [{ displayName }] : [])
  await expect(page.getByRole('textbox', { name: 'メモ', exact: true })).toHaveValue('')
  await expect(page.getByText(secret)).toHaveCount(0)
  const heading = page.getByRole('heading', { name: '所有しているフレンド' })
  if (displayName) {
    await expect(heading).toBeVisible()
    await expect(page.getByText(displayName, { exact: true })).toBeVisible()
  } else {
    await expect(heading).toHaveCount(0)
  }
}

test('E27 相互フレンドだけに所有を表示し、除外・共有停止・所有解除・関係解除を反映する', async ({
  page: owner, browser, baseURL, scenario, signIn,
}) => {
  const { movieId, users } = scenario
  const movie = `/movies/${movieId}`
  const friendContext = await browser.newContext({ baseURL })
  const thirdContext = await browser.newContext({ baseURL })
  try {
    await signIn(users.reader)
    await signIn(users.other, friendContext)
    await signIn(users.writer, thirdContext)
    const friend = await friendContext.newPage()
    const third = await thirdContext.newPage()
    const ownerCode = await getCode(owner)
    const friendCode = await getCode(friend)
    await register(owner, friendCode, false)
    await register(friend, ownerCode, true)
    await owner.goto(movie)
    await owner.getByRole('textbox', { name: 'メモ', exact: true }).fill(secret)
    await button(owner, '保存する').click()
    await expect(owner.getByText('メモを保存しました。')).toBeVisible()
    await consent(owner, true)
    await checkOwners(friend, movieId)

    await owner.goto(movie)
    await owner.getByRole('button', { name: /未所有/ }).click()
    await expect(owner.getByText('所有済みに更新しました。')).toBeVisible()
    await checkOwners(friend, movieId, users.reader.name)
    await checkOwners(third, movieId)

    const excluded = owner.getByRole('checkbox', { name: 'この映画をフレンドに公開しない' })
    for (const hide of [true, false]) {
      const update = owner.waitForResponse(response =>
        response.request().method() === 'PUT' && response.url().endsWith(`/movies/${movieId}/sharing`))
      await excluded.click()
      expect((await update).ok()).toBeTruthy()
      await expect(excluded).toBeChecked({ checked: hide })
      await checkOwners(friend, movieId, hide ? undefined : users.reader.name)
    }

    await consent(owner, false)
    await checkOwners(friend, movieId)
    await consent(owner, true)
    await checkOwners(friend, movieId, users.reader.name)
    await owner.goto(movie)
    await owner.getByRole('button', { name: /所有済み/ }).click()
    await expect(owner.getByText('未所有に更新しました。')).toBeVisible()
    await checkOwners(friend, movieId)
    await owner.getByRole('button', { name: /未所有/ }).click()
    await expect(owner.getByText('所有済みに更新しました。')).toBeVisible()
    await checkOwners(friend, movieId, users.reader.name)

    await owner.goto(settings)
    await button(owner, '解除').click()
    await button(owner, '解除する').click()
    await expect(button(owner, '解除する')).toHaveCount(0)
    await checkOwners(friend, movieId)
  } finally {
    await Promise.all([friendContext.close(), thirdContext.close()])
  }
})
