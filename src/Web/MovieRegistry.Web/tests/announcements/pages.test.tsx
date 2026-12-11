import React from 'react'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import AnnouncementMarkdown from '../../src/announcements/AnnouncementMarkdown'
import { AnnouncementProvider } from '../../src/announcements/AnnouncementProvider'
import { announcementStorageKey } from '../../src/announcements/content'
import { AuthProvider } from '../../src/auth/AuthProvider'
import { signedOutAuthFields } from '../../src/models/auth'
import { AnnouncementDetailPage, AnnouncementsPage } from '../../src/pages/AnnouncementsPage'

const item = {
  id: 'update', title: '検索機能を更新しました', publishedAt: '2025-11-01T09:00:00+09:00',
  category: 'feature', important: true, summary: '検索条件を追加しました。', file: 'articles/update.md',
}

const second = { ...item, id: 'maintenance', title: 'メンテナンスのお知らせ', important: false, category: 'maintenance' }

function renderPages(path = '/announcements') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider value={{
        ...signedOutAuthFields,
        isAuthenticated: true, isLoading: false, appUserId: 'reader', userId: 'reader', accountName: 'Reader',
        accessToken: 'test-token', roles: ['User'], login: async () => {}, logout: async () => {},
      }}>
        <AnnouncementProvider>
          <Routes>
            <Route path="/announcements" element={<AnnouncementsPage />} />
            <Route path="/announcements/:id" element={<AnnouncementDetailPage />} />
          </Routes>
        </AnnouncementProvider>
      </AuthProvider>
    </MemoryRouter>,
  )
}

afterEach(() => {
  vi.unstubAllGlobals()
  localStorage.clear()
})

it('lists important and unread announcements and filters without downloading articles', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json([item, second]))
  vi.stubGlobal('fetch', fetch)
  renderPages()
  const latest = await screen.findByRole('region', { name: '最新のお知らせ' })
  expect(within(latest).getByText('重要')).toBeVisible()
  expect(within(latest).getAllByText('未読')).toHaveLength(2)
  expect(screen.getByRole('link', { name: 'お知らせ（未読2件）' })).toBeVisible()
  fireEvent.click(screen.getByRole('button', { name: 'メンテナンス' }))
  expect(within(latest).getByText(second.title)).toBeVisible()
  expect(within(latest).queryByText(item.title)).not.toBeInTheDocument()
  expect(fetch).toHaveBeenCalledTimes(1)
})

it('renders Markdown safely', () => {
  const markdown = [
    '## 主な変更点', '', '- **高速化**', '', '| 結果 |', '| --- |', '| 改善 |', '',
    '[危険](javascript:alert)', '', '<button>生HTML</button>', '',
    '![許可画像](media/cover.png)', '![外部画像](https://example.org/cover.png)',
  ].join('\n')
  render(<AnnouncementMarkdown body={markdown} source={new URL('https://news.example/announcements/articles/update.md')} />)
  expect(screen.getByRole('heading', { name: '主な変更点' })).toBeVisible()
  expect(screen.getByRole('table')).toBeVisible()
  expect(screen.getByText('高速化', { selector: 'strong' })).toBeVisible()
  expect(screen.queryByRole('link', { name: '危険' })).not.toBeInTheDocument()
  expect(screen.queryByRole('button', { name: '生HTML' })).not.toBeInTheDocument()
  expect(screen.getByRole('img', { name: '許可画像' })).toBeVisible()
  expect(screen.queryByRole('img', { name: '外部画像' })).not.toBeInTheDocument()
})

it('saves read state after opening the detail directly and loading the article', async () => {
  const fetch = vi.fn().mockResolvedValueOnce(Response.json([item])).mockResolvedValueOnce(new Response('本文'))
  vi.stubGlobal('fetch', fetch)
  renderPages('/announcements/update')
  expect(await screen.findByRole('heading', { name: item.title })).toBeVisible()
  expect(screen.getByRole('link', { name: 'お知らせ一覧へ' })).toBeVisible()
  await waitFor(() => expect(localStorage.getItem(announcementStorageKey('reader'))).toBe('["update"]'))
  expect(screen.queryByRole('link', { name: /お知らせ（未読/ })).not.toBeInTheDocument()
})

it('shows an empty state with no unread badge', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json([])))
  renderPages()
  expect(await screen.findByText('お知らせはありません。')).toBeVisible()
  expect(screen.queryByRole('link', { name: /お知らせ（未読/ })).not.toBeInTheDocument()
})

it('shows loading, then an error, and permits retry', async () => {
  const fetch = vi.fn()
    .mockImplementationOnce(() => new Promise<Response>(resolve => setTimeout(() => resolve(new Response('', { status: 503 })), 25)))
    .mockResolvedValueOnce(Response.json([]))
  vi.stubGlobal('fetch', fetch)
  renderPages()
  expect(screen.getByText('お知らせを読み込んでいます…')).toBeVisible()
  expect(await screen.findByRole('alert')).toHaveTextContent('お知らせを読み込めませんでした。')
  fireEvent.click(screen.getByRole('button', { name: '再読み込み' }))
  expect(await screen.findByText('お知らせはありません。')).toBeVisible()
})

it('does not fetch an unknown or unpublished article', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json([{ ...item, publishedAt: '2099-01-01T00:00:00Z' }]))
  vi.stubGlobal('fetch', fetch)
  renderPages('/announcements/update')
  expect(await screen.findByRole('alert')).toHaveTextContent('お知らせが見つかりません。')
  expect(fetch).toHaveBeenCalledTimes(1)
})

it('does not mark an article as read when the body request fails', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(Response.json([item])).mockResolvedValueOnce(new Response('', { status: 404 })))
  renderPages('/announcements/update')
  expect(await screen.findByRole('alert')).toHaveTextContent('お知らせの本文が見つかりません。')
  expect(screen.getByRole('link', { name: 'お知らせ（未読1件）' })).toBeVisible()
  expect(localStorage.getItem(announcementStorageKey('reader'))).toBeNull()
})
