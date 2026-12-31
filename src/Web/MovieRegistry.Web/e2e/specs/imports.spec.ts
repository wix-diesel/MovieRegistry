import type { Page } from '@playwright/test'
import { test, expect } from '../support/fixtures'
import type { Scenario } from '../support/types'

async function completeJob(page: Page, scenario: Scenario, input: () => Promise<void>) {
  await page.goto('/settings/movie-registration')
  await input()
  const response = page.waitForResponse(response => response.request().method() === 'POST' && response.url().includes('/movies/import/'))
  await page.getByRole('button', { name: '登録を開始' }).click()
  const submitted = await response
  expect(submitted.ok(), await submitted.text()).toBeTruthy()
  const { taskId } = await submitted.json() as { taskId: string }
  await page.getByRole('link', { name: '結果を見る' }).first().waitFor()
  await page.locator(`a[href="/settings/movie-registration/${taskId}"]`).click()
  await expect.poll(async () => {
    const status = await page.request.get(`/register-api/api/v1/tasks/${taskId}`, {
      headers: { Authorization: `Bearer ${scenario.scenarioId}:${scenario.users.writer.id}:Writer` },
    })
    expect(status.ok(), await status.text()).toBeTruthy()
    return (await status.json() as { status: string }).status
  }, { timeout: 30_000 }).toBe('Completed')
  await page.reload()
  await expect(page.getByRole('heading', { name: '登録結果', exact: true })).toBeVisible()
}

test('E12 TMDB ID入力からジョブ・結果・登録作品へ移動できる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await completeJob(page, scenario, () => page.getByLabel('TMDB ID', { exact: true }).fill('2001'))
  await expect(page.getByRole('row').filter({ hasText: '2001' })).toContainText('登録済み')
  await page.getByRole('row').filter({ hasText: '2001' }).getByRole('link').click()
  await expect(page.getByRole('heading', { name: '取込作品 2001', exact: true })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('heading', { name: '取込作品 2001', exact: true })).toBeVisible()
})

for (const input of ['text', 'csv'] as const) {
  test(`ドラマを選んで${input}の全件をTV作品として一括登録できる`, async ({ page, scenario, signIn }) => {
    await signIn(scenario.users.writer)
    await completeJob(page, scenario, async () => {
      await page.getByRole('radio', { name: 'ドラマ', exact: true }).click()
      if (input === 'text') {
        await page.getByLabel('TMDB ID', { exact: true }).fill('3001,3002')
      } else {
        await page.locator('input[type="file"]').setInputFiles({
          name: 'dramas.csv', mimeType: 'text/csv', buffer: Buffer.from('TMDB ID,Type\n3001,Movie\n3002,\n'),
        })
      }
    })
    for (const id of ['3001', '3002']) {
      const row = page.getByRole('row').filter({ hasText: id })
      await expect(row).toContainText('登録済み')
      await expect(row).toContainText(`Imported TV ${id}`)
    }
    await page.getByRole('row').filter({ hasText: '3001' }).getByRole('link').click()
    await expect(page.getByRole('heading', { name: '取込ドラマ 3001', exact: true })).toBeVisible()
    await page.reload()
    await expect(page.getByRole('heading', { name: '取込ドラマ 3001', exact: true })).toBeVisible()
  })
}

test('E20 CSV入力の成功・失敗・既存スキップの結果とカタログが一致する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await completeJob(page, scenario, () => page.locator('input[type="file"]').setInputFiles({
    name: 'movies.csv', mimeType: 'text/csv', buffer: Buffer.from('TMDB ID\n2002\n999999\n1001\n'),
  }))
  for (const [id, status] of [['2002', '登録済み'], ['999999', '失敗'], ['1001', 'スキップ']])
    await expect(page.getByRole('row').filter({ hasText: id })).toContainText(status)
  await page.setViewportSize({ width: 375, height: 812 })
  const table = page.getByRole('region', { name: '取込結果' })
  await table.press('ArrowRight')
  await expect.poll(() => table.evaluate(element => element.scrollLeft)).toBeGreaterThan(0)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(375)
  await page.getByRole('button', { name: '失敗', exact: true }).press('Enter')
  await expect(page.getByRole('row').filter({ hasText: '999999' })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: '2002' })).toHaveCount(0)
  await page.getByRole('button', { name: 'すべて', exact: true }).press('Enter')
  await expect(page.getByRole('row').filter({ hasText: '2002' })).toBeVisible()
  await page.goto('/movies?q=取込作品 2002')
  await expect(page.getByRole('link', { name: /取込作品 2002/ })).toHaveCount(1)
  await page.goto(`/movies/${scenario.movieId}`)
  await expect(page.getByRole('heading', { name: 'E2E作品 001', exact: true })).toBeVisible()
})

test('E20 JSON入力の更新モードで既存作品を更新し重複作成しない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await completeJob(page, scenario, async () => {
    await page.locator('input[type="file"]').setInputFiles({
      name: 'movies.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify([{
        title: 'JSONで更新した作品', originalTitle: 'JSON Updated', releasedDate: '2020-01-01',
        overview: 'JSONから更新', externalIds: [{ provider: 'Tmdb', externalId: '1001' }],
      }])),
    })
    await page.getByRole('radio', { name: /更新/ }).click()
  })
  await page.goto(`/movies/${scenario.movieId}`)
  await expect(page.getByRole('heading', { name: 'JSONで更新した作品', exact: true })).toBeVisible()
  await page.goto('/movies?q=JSONで更新した作品')
  await expect(page.getByRole('link', { name: /JSONで更新した作品/ })).toHaveCount(1)
})

test('中断後に別画面から戻って進捗を確認し、再実行できる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await page.goto('/settings/movie-registration')
  await page.getByLabel('TMDB ID', { exact: true }).fill('72001,72002')
  const accepted = page.waitForResponse(response => response.request().method() === 'POST' && response.url().includes('/movies/import/'))
  await page.getByRole('button', { name: '登録を開始' }).click()
  const { taskId } = await (await accepted).json() as { taskId: string }

  await page.goto('/movies')
  await expect.poll(async () => {
    const response = await page.request.get(`/register-api/api/v1/tasks/${taskId}`, {
      headers: { Authorization: `Bearer ${scenario.scenarioId}:${scenario.users.writer.id}:Writer` },
    })
    expect(response.ok(), await response.text()).toBeTruthy()
    return (await response.json() as { canRetry: boolean }).canRetry
  }, { timeout: 20_000 }).toBeTruthy()

  await page.goto(`/settings/movie-registration/${taskId}`)
  await expect(page.getByRole('progressbar', { name: 'インポート進捗' })).toHaveAttribute('value', '1')
  await expect(page.getByText('処理が中断されました。')).toBeVisible()
  const retry = page.waitForResponse(response => response.request().method() === 'POST' && response.url().endsWith(`/tasks/${taskId}/retry`))
  await page.getByRole('button', { name: '再実行', exact: true }).click()
  expect((await retry).status()).toBe(202)
  await expect.poll(async () => {
    const response = await page.request.get(`/register-api/api/v1/tasks/${taskId}`, {
      headers: { Authorization: `Bearer ${scenario.scenarioId}:${scenario.users.writer.id}:Writer` },
    })
    return (await response.json() as { status: string }).status
  }).toBe('Completed')
  await page.reload()
  await expect(page.getByRole('row').filter({ hasText: /72001|72002/ })).toHaveCount(2)
  await expect(page.getByRole('progressbar', { name: 'インポート進捗' })).toHaveAttribute('value', '2')
})

test('E21 プレビューで選んだ所有映画だけを追加する', async ({ page, scenario, signIn }) => {
  await signIn()
  await page.goto('/owned/import')
  await page.getByLabel('映画ID', { exact: true }).fill(`${scenario.movieId},${scenario.secondMovieId}`)
  await page.getByRole('button', { name: '登録内容を確認', exact: true }).click()
  await page.getByRole('checkbox', { name: 'E2E作品 002を登録', exact: true }).uncheck()
  await page.getByRole('button', { name: '1作品を所有映画に登録', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('追加 1作品')
  await page.goto('/owned')
  await expect(page.getByRole('link', { name: /E2E作品 001/ })).toBeVisible()
  await expect(page.getByRole('link', { name: /E2E作品 002/ })).toHaveCount(0)
})

test('E21 重複・所有済み・不正・未登録を区別し既存メモを保持する', async ({ page, scenario, signIn }) => {
  await signIn()
  await page.goto(`/movies/${scenario.movieId}`)
  await page.getByRole('textbox', { name: 'メモ', exact: true }).fill('保持するメモ')
  await page.getByRole('button', { name: '保存する', exact: true }).click()
  await expect(page.getByText('メモを保存しました。', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: /未所有/ }).click()
  await expect(page.getByText('所有済みに更新しました。', { exact: true })).toBeVisible()
  await page.goto('/owned/import')
  await page.getByLabel('IDの種類', { exact: true }).selectOption('Mixed')
  await page.getByLabel('映画ID', { exact: true }).fill(`registry:${scenario.movieId},tmdb:1001,registry:${scenario.secondMovieId},registry:999999,invalid`)
  await page.getByRole('button', { name: '登録内容を確認', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('所有済み 1作品')
  await expect(page.getByRole('status')).toContainText('重複 1件')
  await expect(page.getByRole('status')).toContainText('エラー 2件')
  await page.getByRole('button', { name: '1作品を所有映画に登録', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('追加 1作品')
  await page.goto(`/movies/${scenario.movieId}`)
  await expect(page.getByRole('textbox', { name: 'メモ', exact: true })).toHaveValue('保持するメモ')
})

test('E21 入力変更でプレビューを無効にし、再送しても所有登録が重複しない', async ({ page, scenario, signIn }) => {
  await signIn()
  await page.goto('/owned/import')
  await page.getByLabel('映画ID', { exact: true }).fill(String(scenario.movieId))
  await page.getByRole('button', { name: '登録内容を確認', exact: true }).click()
  await expect(page.getByRole('button', { name: '1作品を所有映画に登録', exact: true })).toBeVisible()
  await page.getByLabel('映画ID', { exact: true }).fill(String(scenario.secondMovieId))
  await expect(page.getByRole('button', { name: '1作品を所有映画に登録', exact: true })).toHaveCount(0)
  await page.getByRole('button', { name: '登録内容を確認', exact: true }).click()
  await page.getByRole('button', { name: '1作品を所有映画に登録', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('追加 1作品')
  await page.getByRole('button', { name: '登録内容を確認', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('所有済み 1作品')
  await page.goto('/owned')
  await expect(page.getByRole('link', { name: /E2E作品 002/ })).toHaveCount(1)
})
