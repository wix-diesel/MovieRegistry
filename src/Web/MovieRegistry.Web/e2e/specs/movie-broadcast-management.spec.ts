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

test('JSONで登録した放送予定をCSVで再投入すると重複をスキップする', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await page.goto('/settings/movie-broadcasts')
  const schedule = { band: 'CS', channelName: 'JSON登録局',
    startsAt: '2030-12-02T21:00:00+09:00', endsAt: '2030-12-02T23:00:00+09:00' }

  for (const registered of [true, false]) {
    const json = JSON.stringify({ items: [{ ...schedule, movieId: scenario.movieId }, { ...schedule, movieId: 99999 }] })
    await page.getByRole('button', { name: 'JSON・CSV一括登録', exact: true }).click()
    const csv = ['movieId,band,channelName,startsAt,endsAt', ...[scenario.movieId, 99999].map(id =>
      `${id},CS,${schedule.channelName},2030-12-02 21:00,2030-12-02 23:00`)].join('\n')
    const name = registered ? 'broadcasts.json' : 'broadcasts.csv'
    const input = registered ? json : csv
    await page.getByLabel('JSON・CSVファイル（1MB以下）').setInputFiles({
      name, mimeType: registered ? 'application/json' : 'text/csv', buffer: Buffer.from(input),
    })
    await expect(page.getByLabel('JSON・CSVを貼り付け')).toHaveValue(input)
    await page.getByRole('button', { name: '取り込み内容を確認', exact: true }).click()
    await expect(page.getByText('指定した映画 ID がMovieRegistryに存在しません。')).toBeVisible()
    await page.getByRole('button', { name: '登録を開始', exact: true }).click()
    const job = page.getByRole('row').filter({ hasText: name }).first()
    await expect.poll(async () => {
      if (await job.getByRole('link', { name: '結果を見る' }).count()) return true
      const refresh = page.getByRole('button', { name: '更新', exact: true })
      if (await refresh.isEnabled()) await refresh.click()
      return false
    }).toBe(true)
    await expect(job).toContainText(registered ? '1件登録 / 1件スキップ' : '0件登録 / 2件スキップ')
    await job.getByRole('link', { name: '結果を見る' }).click()
    await expect(page.getByRole('heading', { name: '放送予定の一括登録結果' })).toBeVisible()
    await expect(page.getByRole('link', { name: '映画一括登録のジョブを見る' })).toHaveCount(0)
    if (!registered) await expect(page.getByText('放送予定が重複しています。')).toBeVisible()
    await page.getByRole('link', { name: '一括登録履歴へ', exact: true }).click()
  }
  await page.getByRole('button', { name: '手動登録', exact: true }).click()
  await page.getByLabel('MovieRegistryの映画ID').fill(String(scenario.movieId))
  await page.getByRole('button', { name: '映画を確認', exact: true }).click()
  await expect(page.getByRole('row').filter({ hasText: 'JSON登録局' })).toHaveCount(1)
})

test('同じJSONから新規登録した10作品を1件の映画ジョブで確認できる', async ({ page, scenario, signIn }) => {
  await signIn(scenario.users.writer)
  await page.goto('/settings/movie-broadcasts?view=json')
  const movies = [
    ...Array.from({ length: 90 }, () => ({ movieId: scenario.movieId })),
    ...Array.from({ length: 8 }, (_, index) => ({ tmdbId: 81001 + index })),
    { title: '灯台の映画', productionYear: 2024 },
    { title: '港の映画', tmdbId: 81999 },
  ]
  const items = movies.map((movie, index) => ({
    ...movie, band: 'BS', channelName: 'バッチ登録局',
    startsAt: new Date(Date.UTC(2030, 11, 3, index * 3)).toISOString(),
    endsAt: new Date(Date.UTC(2030, 11, 3, index * 3 + 2)).toISOString(),
  }))
  const json = JSON.stringify({ items })
  await page.getByLabel('JSON・CSVファイル（1MB以下）').setInputFiles({ name: 'hundred.json', mimeType: 'application/json', buffer: Buffer.from(json) })
  await expect(page.getByLabel('JSON・CSVを貼り付け')).toHaveValue(json)
  const tmdbFallback = page.getByRole('radio', { name: '入力した作品情報で登録' })
  await expect(tmdbFallback).toBeDisabled()
  await page.getByRole('radio', { name: '映画も新規登録する' }).check()
  await page.getByRole('button', { name: '取り込み内容を確認', exact: true }).click()
  await expect(page.getByText('8件', { exact: true })).toBeVisible()
  await tmdbFallback.check()
  await page.getByRole('button', { name: '取り込み内容を確認', exact: true }).click()
  await expect(page.getByText('10件', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: '登録を開始', exact: true }).click()
  const job = page.getByRole('row').filter({ hasText: 'hundred.json' })
  await expect.poll(async () => {
    if (await job.getByRole('link', { name: '結果を見る' }).count()) return true
    const refresh = page.getByRole('button', { name: '更新', exact: true })
    if (await refresh.isEnabled()) await refresh.click()
    return false
  }).toBe(true)
  await expect(job).toContainText('100件登録 / 0件スキップ')
  const resultPath = await job.getByRole('link', { name: '結果を見る' }).getAttribute('href')
  await job.getByRole('link', { name: '結果を見る' }).click()
  await page.getByRole('link', { name: '映画一括登録のジョブを見る' }).click()
  await expect(page.getByRole('heading', { name: 'このジョブで登録した映画' })).toBeVisible()
  await expect(page.getByRole('region', { name: '取込結果' }).locator('tbody tr')).toHaveCount(10)
  await expect(page.getByRole('link', { name: '放送予定の一括登録結果を見る' })).toHaveAttribute('href', resultPath!)
  await page.getByRole('link', { name: 'ジョブ一覧へ' }).click()
  await expect(page.getByRole('row').filter({ hasText: 'hundred.json' })).toHaveCount(1)
  await expect(page.getByRole('row').filter({ hasText: 'hundred.json' })).toContainText('10件')
  const taskId = resultPath!.split('/').at(-1)
  const headers = { Authorization: `Bearer ${scenario.scenarioId}:${scenario.users.admin.id}:Admin` }
  const otherOwner = await page.request.get(`/register-api/api/v1/tasks/${taskId}`, { headers })
  expect(otherOwner.status()).toBe(404)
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
  for (const path of ['', '/preview']) {
    const job = await page.request.post(`/register-api/api/v1/broadcast-imports${path}`, { headers, data: { items: [] } })
    expect(job.status()).toBe(403)
  }
})
