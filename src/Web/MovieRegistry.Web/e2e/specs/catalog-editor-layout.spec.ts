import type { Page } from '@playwright/test'
import { expect, png, test } from '../support/fixtures'

const expectNoPageOverflow = (page: Page) =>
  expect.poll(() => page.evaluate(() =>
    document.documentElement.scrollWidth - document.documentElement.clientWidth,
  )).toBe(0)

for (const width of [360, 1440]) {
  test(`登録・編集画面とクレジットダイアログを幅 ${width}px で利用できる`, async ({ page, scenario, signIn }) => {
    await signIn(scenario.users.writer)
    await page.setViewportSize({ width, height: 900 })
    const longName = '長い名称' + 'LongName'.repeat(25)
    const targets = [
      { path: '/movies', id: scenario.movieId, label: '映画', field: 'title', input: '邦題' },
      { path: '/persons', id: scenario.personId, label: '人物', field: 'name', input: '日本語名' },
      { path: '/series', id: scenario.seriesId, label: 'シリーズ', field: 'name', input: 'シリーズ名' },
    ]

    for (const target of targets) {
      await page.goto(`${target.path}/new`)
      await expect(page.getByRole('heading', { name: `${target.label}を登録`, exact: true })).toBeVisible()
      await expect(page.getByLabel(target.input, { exact: true })).toHaveValue('')
      await expect(page.getByText(/画像(が登録されていません|は未登録です)/).first()).toBeVisible()
      await expectNoPageOverflow(page)

      const api = `**/api/v1${target.path}/${target.id}`
      await page.route(api, async (route) => {
        const response = await route.fetch()
        await route.fulfill({ response, json: { ...await response.json(), [target.field]: longName } })
      })
      await page.goto(`${target.path}/${target.id}/edit`)
      await expect(page.getByRole('heading', { name: `${target.label}を編集`, exact: true })).toBeVisible()
      await expect(page.getByLabel(target.input, { exact: true })).toHaveValue(longName)
      await expectNoPageOverflow(page)
      await page.unroute(api)
    }

    await page.goto(`/persons/${scenario.personId}/edit`)
    await page.getByLabel('画像ファイル', { exact: true }).setInputFiles(png)
    const preview = page.getByRole('img', { name: 'プロフィール画像のプレビュー' })
    await expect(preview).toBeVisible()
    const size = await preview.boundingBox()
    if (!size) throw new Error('人物画像のプレビューを測定できませんでした。')
    expect(size.width / size.height).toBeCloseTo(2 / 3, 2)
    await expectNoPageOverflow(page)
    await page.getByRole('button', { name: '削除', exact: true }).press('Enter')

    await page.goto(`/movies/${scenario.secondMovieId}/edit`)
    const opener = page.getByRole('button', { name: 'クレジットを追加', exact: true })
    await opener.press('Enter')
    const dialog = page.getByRole('dialog')
    const search = dialog.getByRole('searchbox', { name: '人物名' })
    await expect(search).toBeFocused()
    await expectNoPageOverflow(page)
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    await expect(opener).toBeFocused()

    await opener.press('Enter')
    await search.fill('E2E出演者')
    await dialog.getByRole('button', { name: 'E2E出演者', exact: true }).press('Enter')
    await dialog.getByRole('button', { name: 'スタッフ', exact: true }).press('Enter')
    await dialog.getByLabel('役職', { exact: true }).selectOption('Director')
    await dialog.getByRole('button', { name: 'クレジットを保存' }).press('Enter')
    await expect(dialog).toHaveCount(0)
    const row = page.getByRole('row').filter({ hasText: 'E2E出演者' })
    await expect(row).toContainText('Director')
    await row.getByRole('button', { name: 'E2E出演者 を編集' }).press('Enter')
    await dialog.getByLabel('役職', { exact: true }).selectOption('Writer')
    await dialog.getByRole('button', { name: 'クレジットを保存' }).press('Enter')
    await expect(dialog).toHaveCount(0)
    await page.reload()
    await expect(row).toContainText('Writer')
  })
}

test('編集データの取得中と失敗を表示し、再読み込みできる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)

  for (const [path, id, heading] of [
    ['movies', scenario.movieId, '映画'],
    ['persons', scenario.personId, '人物'],
    ['series', scenario.seriesId, 'シリーズ'],
  ] as const) {
    const api = `**/api/v1/${path}/${id}`
    let finishRequest = () => {}
    const pending = new Promise<void>((resolve) => { finishRequest = resolve })
    await page.route(api, async (route) => {
      await pending
      await route.fulfill({ status: 503 })
    }, { times: 1 })

    await page.goto(`/${path}/${id}/edit`)
    await expect(page.getByRole('status')).toHaveText(new RegExp(`${heading}情報を読み込み中`))
    finishRequest()
    await expect(page.getByRole('alert')).toBeVisible()
    await page.getByRole('button', { name: '再読み込み' }).press('Enter')
    await expect(page.getByRole('heading', { name: `${heading}を編集`, exact: true })).toBeVisible()
  }
})
