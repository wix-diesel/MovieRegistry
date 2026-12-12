import { test, expect } from '../support/fixtures'

for (const width of [360, 1440]) {
  test(`映画一覧と個人コレクションを幅 ${width}px でキーボード操作できる`, async ({ page, scenario, signIn }) => {
    await page.setViewportSize({ width, height: 900 })
    await signIn()
    const noHorizontalOverflow = async () => {
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
    }

    await page.goto('/movies')
    await expect(page.getByRole('link', { name: '映画を登録' })).toHaveCount(0)
    await expect(page.getByRole('status')).toHaveText('55件')
    await page.keyboard.press('Tab')
    await expect(page.getByRole('link', { name: 'メインコンテンツへ' })).toBeFocused()
    await page.keyboard.press('Enter')
    await expect(page.getByRole('main')).toBeFocused()
    await noHorizontalOverflow()
    const lookup = page.getByRole('search', { name: '映画の絞り込み' })
    await lookup.getByRole('searchbox', { name: '検索' }).fill('E2E Movie 001')
    await lookup.getByRole('button', { name: '検索', exact: true }).press('Enter')
    await expect(page.getByRole('status')).toHaveText('1件')
    const movie = page.getByRole('link', { name: 'movie E2E作品 001' })
    await expect(movie.getByTitle('画像未登録')).toBeVisible()
    await movie.press('Enter')
    const wishlistButton = page.getByRole('button', { name: 'ほしい', exact: true })
    await expect(wishlistButton).toBeEnabled()
    await wishlistButton.press('Enter')
    await expect(page.getByRole('button', { name: /ほしい登録済み/ })).toBeVisible()

    await page.goto(`/tags/${scenario.tagId}/movies`)
    await expect(page.getByRole('heading', { name: '「E2E映画タグ」の映画' })).toBeVisible()
    await expect(movie).toBeVisible()
    await noHorizontalOverflow()

    await page.goto('/dashboard')
    await noHorizontalOverflow()
    await page.getByRole('link', { name: 'ほしい映画 1' }).press('Enter')
    await expect(movie).toContainText('ほしい登録済み')
    await noHorizontalOverflow()

    await page.goto('/owned')
    await expect(page.getByText('所有登録された映画はありません。')).toBeVisible()
    await noHorizontalOverflow()
    await page.getByRole('link', { name: '所有映画を一括登録' }).press('Enter')
    await expect(page.getByRole('link', { name: '未登録作品の映画情報を登録する' })).toHaveCount(0)
    await page.getByLabel('映画ID', { exact: true }).fill(String(scenario.movieId))
    await page.getByRole('button', { name: '登録内容を確認' }).press('Enter')
    await expect(page.getByRole('checkbox', { name: 'E2E作品 001を登録' })).toBeChecked()
    await noHorizontalOverflow()
    await page.getByRole('button', { name: '1作品を所有映画に登録' }).press('Enter')
    await expect(page.getByRole('status')).toContainText('追加 1作品')
    await noHorizontalOverflow()
    await page.getByRole('link', { name: '所有映画を見る' }).press('Enter')
    await expect(movie).toContainText('所有済み')
    await noHorizontalOverflow()
  })
}
