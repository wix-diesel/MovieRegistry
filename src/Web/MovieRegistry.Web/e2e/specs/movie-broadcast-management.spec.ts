import { test, expect } from '../support/fixtures'

for (const { timezoneId, startTime, endTime } of [
  { timezoneId: 'UTC', startTime: '12:00', endTime: '14:00' },
  { timezoneId: 'Asia/Tokyo', startTime: '21:00', endTime: '23:00' },
]) {
  test.describe(timezoneId, () => {
    test.use({ timezoneId })

    test('Writerが管理画面で映画IDを指定して放送予定を登録・編集・削除できる', async ({ page, scenario, signIn }) => {
      await signIn(scenario.users.writer)
      await page.goto('/settings')
      await page.getByRole('button', { name: /BS・CS放送管理/ }).click()
      await expect(page).toHaveURL(/\/settings\/movie-broadcasts$/)
      await page.getByLabel('MovieRegistryの映画ID').fill(String(scenario.movieId))
      await page.getByRole('button', { name: '映画を確認', exact: true }).click()
      await page.getByRole('button', { name: '放送予定を追加', exact: true }).click()
      await page.getByLabel('チャンネル名', { exact: true }).fill('手動登録局')
      await page.getByLabel('開始日時（日本時間）').fill('2030-12-01T21:00')
      await page.getByLabel('終了日時（日本時間）').fill('2030-12-01T23:00')
      await page.getByRole('button', { name: '保存する', exact: true }).click()
      await expect(page.getByRole('dialog')).toHaveCount(0)
      await page.reload()
      await page.getByLabel('MovieRegistryの映画ID').fill(String(scenario.movieId))
      await page.getByRole('button', { name: '映画を確認', exact: true }).click()
      const row = page.getByRole('row').filter({ hasText: '手動登録局' })
      const timeCell = row.getByRole('cell').first()
      await expect(timeCell).toContainText(startTime)
      await expect(timeCell).toContainText(endTime)
      await row.getByRole('button', { name: '編集', exact: true }).click()
      await expect(page.getByLabel('開始日時（日本時間）')).toHaveValue('2030-12-01T21:00')
      await expect(page.getByLabel('終了日時（日本時間）')).toHaveValue('2030-12-01T23:00')
      await page.getByLabel('チャンネル名', { exact: true }).fill('更新した放送局')
      await page.getByRole('button', { name: '保存する', exact: true }).click()
      const updated = page.getByRole('row').filter({ hasText: '更新した放送局' })
      await expect(updated).toBeVisible()
      await updated.getByRole('button', { name: '削除', exact: true }).click()
      await updated.getByRole('button', { name: '削除する', exact: true }).click()
      await expect(updated).toHaveCount(0)
    })
  })
}

test('JSONファイルから登録し再投入では重複をスキップする', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await page.goto('/settings/movie-broadcasts')
  await page.getByRole('button', { name: 'JSON一括登録', exact: true }).click()
  const json = JSON.stringify({ items: [{
    movieId: scenario.movieId, band: 'CS', channelName: 'JSON登録局',
    startsAt: '2030-12-02T21:00:00+09:00', endsAt: '2030-12-02T23:00:00+09:00',
  }] })
  await page.getByLabel('JSONファイル（1MB以下）').setInputFiles({ name: 'broadcasts.json', mimeType: 'application/json', buffer: Buffer.from(json) })
  await expect(page.getByLabel('JSONを貼り付け')).toHaveValue(json)
  await page.getByRole('button', { name: '取り込み内容を確認', exact: true }).click()
  await page.getByRole('button', { name: '1件を登録', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('1件を登録しました。重複0件')
  await page.getByRole('button', { name: '取り込み内容を確認', exact: true }).click()
  await page.getByRole('button', { name: '1件を登録', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('0件を登録しました。重複1件')
  await page.getByRole('button', { name: '手動登録', exact: true }).click()
  await page.getByLabel('MovieRegistryの映画ID').fill(String(scenario.movieId))
  await page.getByRole('button', { name: '映画を確認', exact: true }).click()
  await expect(page.getByRole('row').filter({ hasText: 'JSON登録局' })).toHaveCount(1)
})

test('Userは管理ページと管理用APIを利用できない', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.reader)
  await page.goto('/settings')
  await expect(page.getByRole('heading', { name: '設定', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: /BS・CS放送管理/ })).toHaveCount(0)
  await page.goto('/settings/movie-broadcasts')
  await expect(page.getByRole('heading', { name: 'BS・CS放送管理', exact: true })).toHaveCount(0)
  const headers = { Authorization: `Bearer ${scenario.scenarioId}:${scenario.users.reader.id}:User` }
  const listing = await page.request.get(`/api/v1/movies/${scenario.movieId}/broadcasts/management`, { headers })
  expect(listing.status()).toBe(403)
  const importing = await page.request.post('/api/v1/movie-broadcasts/import', { headers, data: { items: [] } })
  expect(importing.status()).toBe(403)
})
