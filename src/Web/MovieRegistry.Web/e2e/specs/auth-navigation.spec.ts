import { test, expect } from '../support/fixtures'

test('E01 未認証の詳細への直接アクセスはログインへ移動する', async ({ page }) => {
  await page.goto('/movies/1')
  await expect(page).toHaveURL(/\/login$/)
  await expect(page.getByRole('button', { name: 'Sign in with Google' })).toBeVisible()
})

for (const role of ['reader', 'writer', 'admin'] as const) {
  test(`E03 ${role} の編集・管理の表示とURLガード`, async ({ page, scenario, signIn }) => {
    await signIn(scenario.users[role])
    await page.goto(`/movies/${scenario.movieId}`)
    const edit = page.getByRole('button', { name: '作品を編集' })
    const registerBroadcast = page.getByRole('button', { name: '放送予定を登録' })
    if (role === 'reader') {
      await expect(edit).toHaveCount(0)
      await expect(registerBroadcast).toHaveCount(0)
    } else {
      await expect(edit).toBeVisible()
      await expect(registerBroadcast).toBeVisible()
    }
    await page.goto(`/movies/${scenario.movieId}/edit`)
    await expect(page.getByRole('heading', { name: role === 'reader' ? 'アクセス権限がありません' : '映画を編集', exact: true })).toBeVisible()
    await page.goto('/settings')
    const settings = page.getByRole('main')
    await expect(settings.getByRole('button', { name: /プロフィール設定/ })).toBeVisible()
    await expect(settings.getByRole('button', { name: /ライセンスとクレジット/ })).toBeVisible()
    await expect(settings.getByRole('button', { name: /ユーザー管理/ })).toHaveCount(role === 'admin' ? 1 : 0)
    for (const name of [/映画一括登録/, /シリーズ登録/, /人物登録/, /タグ管理/, /BS・CS放送管理/]) {
      await expect(settings.getByRole('button', { name })).toHaveCount(role === 'reader' ? 0 : 1)
    }
    await page.goto('/settings/movie-registration')
    await expect(page.getByRole('heading', { name: role === 'reader' ? 'アクセス権限がありません' : '映画一括登録', exact: true })).toBeVisible()
    await page.goto('/settings/user-management')
    await expect(page.getByRole('heading', { name: role === 'admin' ? 'ユーザー管理' : 'アクセス権限がありません', exact: true })).toBeVisible()
    const response = await page.request.post('/api/v1/movies', {
      headers: { Authorization: `Bearer ${scenario.scenarioId}:${scenario.users[role].id}:${scenario.users[role].role}` },
      data: { title: 'APIの権限制御確認', originalTitle: 'Authorization', releasedDate: '2025-01-01' },
    })
    expect(response.status()).toBe(role === 'reader' ? 403 : 200)
    if (role !== 'reader') {
      const created = await response.json() as { id: number }
      await page.goto(`/movies/${created.id}`)
      await expect(page.getByRole('heading', { name: 'APIの権限制御確認', exact: true })).toBeVisible()
    }
  })
}

test('E03 ロールのない認証済みユーザーは閲覧できない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.noRole)
  await page.goto('/movies')
  await expect(page).toHaveURL(/\/registration-pending$/)
})

test('E04 検索・ソート・ページ条件が詳細から戻った後と再読み込み後に保持される', async ({ page, signIn }) => {
  await signIn()
  await page.goto('/movies')
  const query = 'E2E作品'
  const search = page.getByLabel('検索', { exact: true })
  const sort = page.getByLabel('並び順', { exact: true })
  const ascending = page.getByRole('button', { name: /昇順/ })
  const secondPage = page.getByRole('navigation', { name: 'movies pagination' }).getByRole('button', { name: '2', exact: true })
  // URL が更新されても画面が以前の条件を使うことがあるため、各条件での一覧取得を待つ。
  const waitForSearch = (sortBy: string) => page.waitForResponse((response) => {
    const { pathname, searchParams } = new URL(response.url())
    return pathname === '/api/v1/movies/search' && response.ok()
      && searchParams.get('query') === query && searchParams.get('sortBy') === sortBy
  })

  const searchApplied = waitForSearch('createdAt')
  await search.fill(query)
  await search.press('Enter')
  await searchApplied
  await Promise.all([waitForSearch('title'), sort.selectOption('title')])
  await ascending.click()
  await expect(ascending).toHaveAttribute('aria-pressed', 'true')
  await secondPage.click()
  const conditionUrl = `/movies?${new URLSearchParams({ q: query, sort: 'title', dir: 'asc', page: '2' })}`
  await expect(page).toHaveURL(conditionUrl)
  await expect(secondPage).toHaveAttribute('aria-current', 'page')
  await page.getByRole('link', { name: 'movie E2E作品 051', exact: true }).click()
  await expect(page).toHaveURL(/\/movies\/\d+$/)
  await expect(page.getByRole('heading', { name: 'E2E作品 051', exact: true })).toBeVisible()
  await page.goBack()
  await expect(page).toHaveURL(conditionUrl)
  await page.reload()
  await expect(search).toHaveValue(query)
  await expect(sort).toHaveValue('title')
  await expect(ascending).toHaveAttribute('aria-pressed', 'true')
  await expect(secondPage).toHaveAttribute('aria-current', 'page')
  await expect(page.getByRole('heading', { name: 'E2E作品 051', exact: true })).toBeVisible()
  await search.fill('E2E作品 001')
  await search.press('Enter')
  await expect(page).toHaveURL(`/movies?${new URLSearchParams({ q: 'E2E作品 001', sort: 'title', dir: 'asc' })}`)
  await expect(page.getByRole('heading', { name: 'E2E作品 001', exact: true })).toBeVisible()
})

test('E05 トップの人物一覧と映画・人物間の導線が正しい対象を開く', async ({ page, scenario, signIn }) => {
  await signIn()
  await page.goto('/top')
  await page.getByRole('heading', { name: '最近追加された人物' }).locator('xpath=ancestor::section[1]').getByRole('link', { name: /人物一覧/ }).click()
  await expect(page).toHaveURL(/\/people$/)
  await expect(page.getByText('E2E出演者', { exact: true })).toBeVisible()
  await page.goto(`/movies/${scenario.movieId}`)
  await page.getByRole('link', { name: /E2E出演者/ }).click()
  await expect(page).toHaveURL(new RegExp(`/persons/${scenario.personId}$`))
  await page.getByRole('link', { name: /E2E作品 001/ }).click()
  await expect(page).toHaveURL(new RegExp(`/movies/${scenario.movieId}$`))
})
