import React from 'react'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { OssLicensesPage } from '../../src/pages/OssLicensesPage'

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'test-account' }),
}))

const licenses = [
  { name: 'react', version: '19.0.0', identifier: 'MIT', text: 'Copyright React contributors\nMIT license text' },
  { name: 'scheduler', version: '1.0.0', identifier: 'MIT', text: '<script>alert("license")</script>' },
]

const renderPage = () => render(<MemoryRouter initialEntries={['/settings/oss-licenses']}>
  <Routes>
    <Route path="/settings/oss-licenses" element={<OssLicensesPage />} />
    <Route path="/settings" element={<h1>設定画面</h1>} />
  </Routes>
</MemoryRouter>)

afterEach(() => vi.unstubAllGlobals())

describe('OSSライセンス画面', () => {
  it.each(['react', '@firebase/auth'])('パッケージ情報のURLを正しく生成する: %s', async name => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => [{ name, version: '1.2.3', text: 'MIT' }] }))
    renderPage()
    const link = await screen.findByRole('link', { name: /パッケージ情報/ })
    expect(link).toHaveAttribute('href', `https://www.npmjs.com/package/${name}/v/1.2.3`)
  })

  it('生成したJSONを表示し、検索・フィルターや使用目的は表示しない', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => licenses }))
    renderPage()
    expect(await screen.findByText('2件')).toBeInTheDocument()
    expect(screen.getByText('19.0.0')).toBeInTheDocument()
    expect(screen.getByText(/Copyright React contributors/)).toBeInTheDocument()
    expect(screen.getByText('<script>alert("license")</script>')).toBeInTheDocument()
    expect(document.querySelector('main script')).toBeNull()
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox')).not.toBeInTheDocument()
    expect(document.querySelector('main')).not.toHaveTextContent('UIコンポーネント')
    const links = screen.getAllByRole('link', { name: /パッケージ情報/ })
    expect(links[0]).toHaveAttribute('rel', 'noopener noreferrer')
  })

  it('全件開閉と個別開閉にボタンのラベルが追従し、設定画面へ戻れる', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => licenses }))
    renderPage()
    const user = userEvent.setup()
    const expand = await screen.findByRole('button', { name: 'すべて展開' })
    const details = [...document.querySelectorAll('details')]
    expect(details.map(item => item.open)).toEqual([true, false])
    await user.click(expand)
    await waitFor(() => expect(details.every(item => item.open)).toBe(true))
    await user.click(screen.getByRole('button', { name: 'すべて折りたたむ' }))
    await waitFor(() => expect(details.every(item => !item.open)).toBe(true))
    await user.click(details[0].querySelector('summary')!)
    await user.click(details[1].querySelector('summary')!)
    expect(await screen.findByRole('button', { name: 'すべて折りたたむ' })).toBeInTheDocument()
    await user.click(screen.getByRole('link', { name: '設定に戻る' }))
    expect(screen.getByRole('heading', { name: '設定画面' })).toBeInTheDocument()
  })

  it('読み込み失敗から再試行でき、本文のないパッケージも案内する', async () => {
    const fetch = vi.fn().mockResolvedValueOnce({ ok: false })
      .mockResolvedValueOnce({ ok: true, json: async () => [{ name: 'no-text', version: '1.0.0' }] })
    vi.stubGlobal('fetch', fetch)
    renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent('読み込めませんでした')
    const credits = within(screen.getByRole('region', { name: '外部サービスのクレジット' }))
    expect(credits.getByRole('link', { name: 'TMDB' })).toHaveAttribute('href', 'https://www.themoviedb.org')
    expect(credits.getByText('This product uses the TMDB API but is not endorsed or certified by TMDB.')).toBeVisible()
    expect(credits.getByText(/Wikipedia の「W」アイコン/)).toBeVisible()
    await userEvent.click(screen.getByRole('button', { name: '再読み込み' }))
    expect(await screen.findByText('1件')).toBeInTheDocument()
    expect(screen.getByText(/ライセンス本文は配布元/)).toBeInTheDocument()
    expect(fetch).toHaveBeenCalledTimes(2)
  })

  it('0件の場合は空の一覧として表示する', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => [] }))
    renderPage()
    expect(await screen.findByText('0件')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'すべて展開' })).not.toBeInTheDocument()
  })
})
