import type { Locator, Page } from '@playwright/test'
import { expect, test } from '../support/fixtures'

const expectNoPageOverflow = (page: Page) =>
  expect.poll(() => page.evaluate(() =>
    document.documentElement.scrollWidth - document.documentElement.clientWidth,
  )).toBe(0)

const expectTwoLineTitle = async (title: Locator, fullText: string) => {
  await expect(title).toHaveAttribute('title', fullText)
  await expect(title).toHaveText(fullText)
  const dimensions = await title.evaluate(element => {
    const style = getComputedStyle(element)
    return { height: element.getBoundingClientRect().height, lineHeight: parseFloat(style.lineHeight) }
  })
  expect(dimensions.height).toBeLessThanOrEqual(dimensions.lineHeight * 2 + 1)
}

test('トップと映画詳細はデスクトップとスマートフォンで横にはみ出さず、操作をキーボードで行える', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  const longTitle = 'シアターデザイン ' + 'LongMovieTitle'.repeat(12)

  await page.route('**/api/v1/movies/search?take=10&**', async route => {
    const response = await route.fetch()
    const data = await response.json()
    await route.fulfill({ response, json: {
      ...data,
      results: data.results.map((movie: { title: string }) => ({ ...movie, title: longTitle })),
    } })
  })

  await page.route(`**/api/v1/movies/${scenario.movieId}/core`, async (route) => {
    const response = await route.fetch()
    await route.fulfill({ response, json: {
      ...await response.json(),
      title: longTitle,
      externalIds: [
        { provider: 'Tmdb', externalId: '793' },
        { provider: 'Wikipedia', url: 'https://ja.wikipedia.org/wiki/ブルーベルベット' },
        { provider: 'AllMovie', externalId: 'v6299' },
      ],
    } })
  })

  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/top')
  await expect(page.getByRole('navigation', { name: 'メインメニュー' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'メニュー', exact: true })).toHaveCount(0)
  const recentMovies = page.getByRole('region', { name: '最近追加された映画一覧' })
  await expect(recentMovies.getByRole('heading', { level: 3 })).toHaveCount(10)
  for (const width of [1440, 375]) {
    await page.setViewportSize({ width, height: 900 })
    await expectTwoLineTitle(page.locator('.top-hero h1'), longTitle)
    await expectTwoLineTitle(recentMovies.getByRole('heading', { level: 3 }).first(), longTitle)
  }
  await page.setViewportSize({ width: 1440, height: 900 })
  const portrait = page.getByRole('region', { name: '最近追加された人物一覧' }).locator('.catalog-tile-poster').first()
  await expect(portrait).toBeVisible()
  const assertPortraitRatio = async () => {
    const size = await portrait.boundingBox()
    if (!size) throw new Error('人物写真の表示領域を測定できませんでした。')
    expect(size.width / size.height).toBeCloseTo(2 / 3, 2)
  }
  await assertPortraitRatio()
  await expectNoPageOverflow(page)

  await page.goto(`/movies/${scenario.movieId}`)
  await expect(page.getByRole('heading', { name: longTitle, exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: /E2E出演者/ })).toBeVisible()

  const hero = page.locator('.movie-detail-hero')
  const edit = hero.getByRole('button', { name: '作品を編集' })
  const record = page.getByRole('complementary', { name: '評価・メモ' })
  const externalLinks = page.getByRole('region', { name: '外部リンク' })
  const pixelTolerance = 2
  for (const viewport of [{ width: 1440, height: 900 }, { width: 375, height: 812 }]) {
    await page.setViewportSize(viewport)
    await expectTwoLineTitle(hero.getByRole('heading', { name: longTitle }), longTitle)
    await expectNoPageOverflow(page)
    await expect(externalLinks.getByRole('link')).toHaveCount(2)
    const [heroBox, editBox, recordBox, linksBox, tmdbBox, wikipediaBox] = await Promise.all([
      hero.boundingBox(), edit.boundingBox(), record.boundingBox(), externalLinks.boundingBox(),
      externalLinks.getByRole('link', { name: 'TMDB' }).boundingBox(),
      externalLinks.getByRole('link', { name: 'Wikipedia' }).boundingBox(),
    ])
    if (!heroBox || !editBox || !recordBox || !linksBox || !tmdbBox || !wikipediaBox) {
      throw new Error('映画詳細の表示位置を測定できませんでした。')
    }
    const editRightGap = heroBox.x + heroBox.width - editBox.x - editBox.width
    const editBottomGap = heroBox.y + heroBox.height - editBox.y - editBox.height
    expect(Math.abs(editRightGap - 12)).toBeLessThanOrEqual(pixelTolerance)
    expect(Math.abs(editBottomGap - 12)).toBeLessThanOrEqual(pixelTolerance)
    expect(Math.abs(linksBox.x - recordBox.x)).toBeLessThanOrEqual(pixelTolerance)
    expect(linksBox.y).toBeGreaterThan(recordBox.y + recordBox.height)
    expect(wikipediaBox.y).toBeGreaterThan(tmdbBox.y + tmdbBox.height)
    expect(Math.abs(wikipediaBox.width - tmdbBox.width)).toBeLessThanOrEqual(pixelTolerance)
  }
  const registerBroadcast = page.getByRole('button', { name: '放送予定を登録' })
  await registerBroadcast.press('Enter')
  const dialog = page.getByRole('dialog', { name: '放送予定を登録' })
  await expect(dialog).toBeVisible()
  await expect(dialog.getByLabel('放送種別')).toBeFocused()
  expect(await dialog.evaluate(element => element.scrollWidth - element.clientWidth)).toBe(0)
  await page.keyboard.press('Escape')
  await expect(dialog).toHaveCount(0)
  await expect(registerBroadcast).toBeFocused()

  await registerBroadcast.press('Enter')
  const date = new Date(Date.now() + 86_400_000).toISOString().slice(0, 10)
  await dialog.getByLabel('チャンネル名', { exact: true }).fill('シアター検証局')
  await dialog.getByLabel('開始日時（日本時間）').fill(`${date}T20:00`)
  await dialog.getByLabel('終了日時（日本時間）').fill(`${date}T22:00`)
  await dialog.getByRole('button', { name: '保存する' }).press('Enter')
  await expect(dialog).toHaveCount(0)
  await expect(page.getByText('シアター検証局')).toBeVisible()

  await page.goto('/top')
  await expect(portrait).toBeVisible()
  await assertPortraitRatio()
  await expectNoPageOverflow(page)
  await recentMovies.press('End')
  await expect.poll(() => recentMovies.evaluate(element => element.scrollLeft)).toBeGreaterThan(0)

  const menu = page.getByRole('button', { name: 'メニュー', exact: true })
  await menu.press('Enter')
  await expect(page.getByRole('navigation', { name: 'メインメニュー' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(menu).toBeFocused()
  await expect(menu).toHaveAttribute('aria-expanded', 'false')
  await page.getByRole('button', { name: '映画検索を開く' }).press('Enter')
  const search = page.getByRole('searchbox', { name: '映画を検索' })
  await expect(search).toBeFocused()
  await search.fill('E2E作品 001')
  await search.press('Enter')
  await expect(page).toHaveURL(`/movies?${new URLSearchParams({ q: 'E2E作品 001' })}`)
})

test('トップは取得中・取得失敗・空一覧でも一覧への導線を表示する', async ({ page, signIn }) => {
  await signIn()
  let finishRequest = () => {}
  const pending = new Promise<void>((resolve) => { finishRequest = resolve })
  const moviesUrl = '**/api/v1/movies/search?take=10&**'
  await page.route(moviesUrl, async (route) => {
    await pending
    await route.fulfill({ status: 503 })
  })
  await page.route('**/api/v1/persons/search?take=10&**', route => route.fulfill({ json: { results: [] } }))

  try {
    await page.goto('/top')
    await expect(page.getByText('最近追加された映画を読み込み中...')).toBeVisible()
    await expect(page.getByText('最近追加された人物はありません。')).toBeVisible()
    await expect(page.getByRole('link', { name: '映画一覧' })).toHaveAttribute('href', '/movies')
    await expect(page.getByRole('link', { name: '人物一覧' })).toHaveAttribute('href', '/people')
  } finally {
    finishRequest()
  }

  await expect(page.getByRole('alert')).toContainText('最近追加された映画を取得できませんでした。')
  await page.unroute(moviesUrl)
  await page.getByRole('button', { name: '再読み込み' }).click()
  await expect(page.getByRole('region', { name: '最近追加された映画一覧' })).toBeVisible()
})

test('設定・カタログ運用の6画面がデスクトップとスマートフォンで横にはみ出さない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  const longTitle = 'LongMovieTitle'.repeat(20)
  await page.route(`**/api/v1/movies/${scenario.movieId}/core`, async route => {
    const response = await route.fetch()
    await route.fulfill({ response, json: { ...await response.json(), title: longTitle, mainImageUrl: null, images: [] } })
  })
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/settings')
  await expect(page.getByRole('heading', { name: '作品の登録・管理' })).toBeVisible()

  async function checkWidths() {
    for (const width of [1440, 375]) {
      await page.setViewportSize({ width, height: 900 })
      await expectNoPageOverflow(page)
    }
  }

  await checkWidths()
  await page.getByRole('button', { name: /タグ管理/ }).press('Space')
  const personTags = page.getByRole('button', { name: '人物タグ', exact: true })
  await personTags.press('Enter')
  await expect(personTags).toHaveAttribute('aria-pressed', 'true')
  const name = 'PersonTag'.repeat(5)
  await page.getByLabel('新しいタグ名').fill(name)
  const addTag = page.getByRole('button', { name: 'タグを追加' })
  await expect(addTag).toBeEnabled()
  await addTag.press('Enter')
  await expect(page.getByRole('cell', { name, exact: true })).toBeVisible()
  await checkWidths()
  const rename = page.getByRole('button', { name: `${name} を編集` })
  await rename.press('Enter')
  const dialog = page.getByRole('dialog', { name: 'タグ名を変更' })
  const renameInput = dialog.getByLabel('タグ名')
  await expect(renameInput).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(dialog).toHaveCount(0)
  await expect(rename).toBeFocused()
  await rename.press('Enter')
  await renameInput.fill('変更した人物タグ')
  await dialog.getByRole('button', { name: '変更を保存' }).press('Enter')
  await page.getByRole('button', { name: '変更した人物タグ を削除' }).press('Enter')
  await page.getByRole('dialog').getByRole('button', { name: '削除する' }).press('Enter')
  await expect(page.getByRole('cell', { name: '変更した人物タグ' })).toHaveCount(0)

  await page.getByRole('navigation', { name: 'パンくずリスト' }).getByRole('link', { name: '設定' }).press('Enter')
  await page.getByRole('button', { name: /BS・CS放送管理/ }).press('Enter')
  await page.getByLabel('MovieRegistryの映画ID').fill(String(scenario.movieId))
  await page.getByRole('button', { name: '映画を確認' }).press('Enter')
  await expect(page.getByRole('link', { name: longTitle })).toBeVisible()
  await expect(page.locator('.settings-film-poster img')).toHaveAttribute('src', '/no-image.svg')
  await expect(page.getByText('放送予定はまだ登録されていません。')).toBeVisible()
  await checkWidths()

  await page.goto('/settings/movie-registration')
  await expect(page.getByText('ジョブがありません')).toBeVisible()
  await checkWidths()
  const submitted = page.waitForResponse(response =>
    response.request().method() === 'POST' && response.url().includes('/movies/import/text'))
  await page.getByLabel('TMDB ID', { exact: true }).fill('999999')
  await page.getByRole('button', { name: '登録を開始' }).press('Enter')
  expect((await submitted).ok()).toBeTruthy()
  await page.getByRole('link', { name: '結果を見る' }).press('Enter')
  await expect(page.getByRole('heading', { name: '実行概要' })).toBeVisible()
  await checkWidths()

  await page.goto('/settings/oss-licenses')
  await expect(page.getByRole('heading', { name: 'ライセンスとクレジット' })).toBeVisible()
  await expect(page.getByRole('region', { name: '外部サービスのクレジット' }).getByRole('link', { name: 'TMDB' })).toBeVisible()
  await expect(page.getByRole('heading', { name: /利用パッケージ/ })).toBeVisible()
  const packageSummary = page.locator('main summary').first()
  await expect(packageSummary).toBeVisible()
  await packageSummary.press('Enter')
  await expect(page.locator('main details').first()).not.toHaveAttribute('open')
  await checkWidths()
})

test('登録履歴は取得中・取得エラー・空一覧を区別し、更新で復帰する', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  let finishRequest = () => {}
  const pending = new Promise<void>(resolve => { finishRequest = resolve })
  const endpoint = '**/register-api/api/v1/tasks'
  await page.route(endpoint, async route => {
    await pending
    await route.fulfill({ status: 503 })
  })

  try {
    await page.goto('/settings/movie-registration')
    await expect(page.getByRole('status')).toHaveText('登録履歴を読み込み中...')
    await expect(page.getByText('ジョブがありません')).toHaveCount(0)
  } finally {
    finishRequest()
  }

  await expect(page.getByRole('alert')).toContainText('タスク一覧の取得に失敗しました')
  await page.unroute(endpoint)
  await page.getByRole('button', { name: '更新', exact: true }).press('Enter')
  await expect(page.getByText('ジョブがありません')).toBeVisible()
})
