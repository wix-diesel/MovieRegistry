import type { Page } from '@playwright/test'
import { expect, test } from '../support/fixtures'

const expectNoPageOverflow = (page: Page) =>
  expect.poll(() => page.evaluate(() =>
    document.documentElement.scrollWidth - document.documentElement.clientWidth,
  )).toBe(0)

for (const width of [360, 1440]) {
  test(`人物とシリーズの閲覧を幅 ${width}px でキーボード操作できる`, async ({ page, scenario, signIn }) => {
    const writer = scenario.users.writer
    const headers = { Authorization: `Bearer ${scenario.scenarioId}:${writer.id}:${writer.role}` }
    for (const role of ['Director', 'Writer']) {
      const response = await page.request.post(`/api/v1/movies/${scenario.secondMovieId}/credits`, {
        headers,
        data: { personId: scenario.personId, role, characterName: '' },
      })
      expect(response.ok(), await response.text()).toBeTruthy()
    }

    await signIn(width === 1440 ? writer : scenario.users.reader)
    await page.setViewportSize({ width, height: 900 })

    const longName = 'E2E出演者' + 'LongName'.repeat(20)
    const personApi = `**/api/v1/persons/${scenario.personId}`
    await page.route(personApi, async (route) => {
      const response = await route.fetch()
      await route.fulfill({ response, json: { ...await response.json(), name: longName } })
    })
    await page.route('**/api/v1/persons/search?**', async (route) => {
      const response = await route.fetch()
      const data = await response.json()
      await route.fulfill({
        response,
        json: { ...data, results: data.results.map((person: { id: number; name: string }) =>
          person.id === scenario.personId ? { ...person, name: longName } : person) },
      })
    })

    await page.goto('/people')
    await expect(page.getByRole('heading', { name: '人物一覧' })).toBeVisible()
    await expect(page.getByRole('link', { name: '人物を登録' })).toHaveCount(width === 1440 ? 1 : 0)
    await page.keyboard.press('Tab')
    await expect(page.getByRole('link', { name: 'メインコンテンツへ' })).toBeFocused()
    await page.keyboard.press('Enter')
    await expect(page.getByRole('main')).toBeFocused()
    const personSearch = page.getByRole('searchbox', { name: '人物を検索' })
    await personSearch.fill('E2E Actor')
    await personSearch.press('Enter')
    await expect(page).toHaveURL('/people?q=E2E+Actor')

    const personLink = page.getByRole('link', { name: new RegExp(longName) })
    const portrait = personLink.getByTitle('画像未登録')
    await expect(portrait).toBeVisible()
    const expectPortraitRatio = async () => {
      const size = await portrait.boundingBox()
      if (!size) throw new Error('人物写真の表示領域を測定できませんでした。')
      expect(size.width / size.height).toBeCloseTo(2 / 3, 2)
    }
    await expectPortraitRatio()
    await expectNoPageOverflow(page)
    await personLink.press('Enter')

    await expect(page.getByRole('heading', { name: longName })).toBeVisible()
    await expect(page.getByText('テスト用の人物', { exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: '人物を編集' })).toHaveCount(width === 1440 ? 1 : 0)
    await expectNoPageOverflow(page)
    await page.getByRole('link', { name: 'E2E人物タグ' }).press('Enter')
    await expect(page.getByRole('heading', { name: '「E2E人物タグ」の人物' })).toBeVisible()
    await expectPortraitRatio()
    await expectNoPageOverflow(page)
    await personLink.press('Enter')

    await page.getByRole('link', { name: '出演作品をすべて見る' }).press('Enter')
    const castCard = page.getByRole('link', { name: 'movie E2E作品 001' })
    await expect(castCard).toHaveAccessibleDescription('主人公')
    await expect(castCard.getByTitle('画像未登録')).toBeVisible()
    await expectNoPageOverflow(page)
    await castCard.press('Enter')
    await expect(page).toHaveURL(`/movies/${scenario.movieId}`)
    await page.goBack()
    await page.getByRole('link', { name: '人物詳細へ戻る' }).press('Enter')
    await page.getByRole('link', { name: 'スタッフ作品をすべて見る' }).press('Enter')
    await page.getByRole('searchbox', { name: '作品を検索' }).fill('Director')
    await page.getByRole('button', { name: '検索', exact: true }).press('Enter')
    const crewCard = page.getByRole('link', { name: 'movie E2E作品 002' })
    await expect(crewCard).toContainText('Director')
    await expect(crewCard).toContainText('Writer')
    await expectNoPageOverflow(page)

    const posterUrl = 'http://127.0.0.1:5199/__test/pixel.png'
    const poster = await page.request.post(`/api/v1/movies/${scenario.movieId}/images/external`, {
      headers,
      data: { url: posterUrl, description: 'Poster' },
    })
    expect(poster.ok(), await poster.text()).toBeTruthy()

    const seriesName = 'E2Eシリーズ' + 'LongSeries'.repeat(20)
    const rename = await page.request.put(`/api/v1/series/${scenario.seriesId}`, {
      headers,
      data: { name: seriesName, description: 'テスト用シリーズ' },
    })
    expect(rename.ok(), await rename.text()).toBeTruthy()

    await page.goto('/series')
    await expect(page.getByRole('link', { name: 'シリーズを登録' })).toHaveCount(width === 1440 ? 1 : 0)
    const seriesLink = page.getByRole('link', { name: seriesName })
    await expect(seriesLink.getByTitle('画像未登録')).toBeVisible()
    await expectNoPageOverflow(page)
    await seriesLink.press('Enter')
    await expect(page.getByRole('heading', { name: seriesName })).toBeVisible()
    await expect(page.getByRole('link', { name: 'シリーズを編集' })).toHaveCount(width === 1440 ? 1 : 0)
    await page.getByLabel('並び順').selectOption('title')
    const seriesMovie = page.getByRole('region', { name: '映画一覧' }).getByRole('link', { name: 'movie E2E作品 001' })
    await expect(seriesMovie.locator('img')).toHaveAttribute('src', posterUrl)
    await expect.poll(() => seriesMovie.locator('img').evaluate((img) => (img as HTMLImageElement).naturalWidth)).toBeGreaterThan(0)
    await expectNoPageOverflow(page)
    await seriesMovie.press('Enter')
    await expect(page).toHaveURL(`/movies/${scenario.movieId}`)
  })
}

test('シリーズ一覧ではポスターを優先し、画像全体を縦長の枠に表示する', async ({ page, signIn }) => {
  await signIn()
  const posterPath = '/__test/pixel.png?image=poster'
  const backdropPath = '/__test/pixel.png?image=backdrop'
  await page.route('**/api/v1/series', (route) => route.fulfill({ json: [
    { id: 1, name: 'ポスター付きシリーズ', posterPath, backdropPath },
    { id: 2, name: '背景画像のみのシリーズ', backdropPath },
  ] }))

  await page.goto('/series')
  const posters = [
    { name: 'ポスター付きシリーズ', path: posterPath },
    { name: '背景画像のみのシリーズ', path: backdropPath },
  ]
  for (const width of [360, 1440]) {
    await page.setViewportSize({ width, height: 900 })
    for (const { name, path } of posters) {
      const image = page.getByRole('link', { name }).locator('img')
      await image.scrollIntoViewIfNeeded()
      await expect(image).toHaveAttribute('src', path)
      await expect(image).toHaveCSS('object-fit', 'contain')
      await expect.poll(() => image.evaluate((element) => {
        const { width, height } = element.getBoundingClientRect()
        return width / height
      })).toBeCloseTo(2 / 3, 2)
    }
    await expectNoPageOverflow(page)
  }
})

test('人物の取得中と失敗を表示し、再試行後に空のクレジットが表示される', async ({ page, scenario, signIn }) => {
  await signIn()
  const personApi = `**/api/v1/persons/${scenario.personId}`
  let finishRequest = () => {}
  const pending = new Promise<void>((resolve) => { finishRequest = resolve })
  await page.route(personApi, async (route) => {
    await pending
    await route.fulfill({ status: 503 })
  })
  try {
    await page.goto(`/persons/${scenario.personId}`)
    await expect(page.getByRole('status')).toContainText('人物情報を読み込み中')
  } finally {
    finishRequest()
  }
  await expect(page.getByRole('alert')).toBeVisible()
  await page.unroute(personApi)
  await page.route(`${personApi}/movies`, (route) => route.fulfill({ json: { cast: [], crew: [] } }))
  await page.getByRole('button', { name: '再読み込み' }).press('Enter')
  await expect(page.getByRole('heading', { name: 'E2E出演者' })).toBeVisible()
  await expect(page.getByText('作品がありません。', { exact: true })).toHaveCount(2)
  await page.goto(`/persons/${scenario.personId}/cast`)
  await expect(page.getByText('表示できる作品がありません。')).toBeVisible()
})

test('シリーズ詳細は再試行でき、収録作品が空の場合は空表示になる', async ({ page, scenario, signIn }) => {
  await signIn()
  const seriesApi = `**/api/v1/series/${scenario.seriesId}`
  await page.route(seriesApi, async (route) => {
    const response = await route.fetch()
    await route.fulfill({ response, json: { ...await response.json(), movieCount: 0, movies: [] } })
  })
  // 後から登録したルートが優先されるため、失敗は最初のリクエストだけに適用する。
  await page.route(seriesApi, (route) => route.fulfill({ status: 503 }), { times: 1 })

  await page.goto(`/series/${scenario.seriesId}`)
  await expect(page.getByRole('alert')).toContainText('シリーズ詳細の取得に失敗しました。')
  await page.getByRole('button', { name: '再試行' }).press('Enter')
  await expect(page.getByText('このシリーズにはまだ映画が登録されていません')).toBeVisible()
})
