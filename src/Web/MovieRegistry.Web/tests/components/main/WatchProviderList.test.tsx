import React from 'react'
import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { MovieWatchProviderGroup } from '../../../src/models/movie'
import { WatchProviderList } from '../../../src/components/main/WatchProviderList'

const flatrateGroup: MovieWatchProviderGroup = {
  offerType: 'flatrate',
  label: '定額見放題',
  providers: [
    { providerId: 8, name: 'Netflix', logoUrl: 'https://image.tmdb.org/t/p/original/netflix.jpg' },
    { providerId: 84, name: 'U-NEXT', logoUrl: 'https://image.tmdb.org/t/p/original/unext.jpg' },
  ],
}

const rentGroup: MovieWatchProviderGroup = {
  offerType: 'rent',
  label: 'レンタル',
  providers: [{ providerId: 10, name: 'Amazon Video', logoUrl: null }],
}

const renderList = (groups: MovieWatchProviderGroup[], watchPageUrl: string | null = null) =>
  render(<WatchProviderList groups={groups} watchPageUrl={watchPageUrl} />)

describe('WatchProviderList', () => {
  it('グループ見出しとサービス名・ロゴを表示する', () => {
    renderList([flatrateGroup])

    expect(screen.getByText('見放題')).toBeInTheDocument()
    expect(screen.getByText('Netflix')).toBeInTheDocument()
    expect(screen.getByText('U-NEXT')).toBeInTheDocument()
    expect(document.querySelectorAll('img.watch-provider-logo')).toHaveLength(2)
  })

  it('API が返した順を保って描画する', () => {
    // 並べ替えは API 側で完結しているため、UI では受け取った順のまま表示する
    renderList([rentGroup, flatrateGroup])

    const labels = Array.from(document.querySelectorAll('.watch-provider-group-label')).map(
      (element) => element.textContent,
    )
    expect(labels).toEqual(['レンタル', '見放題'])

    const names = Array.from(document.querySelectorAll('.watch-provider-name')).map(
      (element) => element.textContent,
    )
    expect(names).toEqual(['Amazon Video', 'Netflix', 'U-NEXT'])
  })

  it('配信情報が空なら何も描画しない', () => {
    const { container } = renderList([])

    expect(container).toBeEmptyDOMElement()
  })

  it('ロゴ URL が null のサービスは名称のみを表示する', () => {
    renderList([rentGroup])

    expect(screen.getByText('Amazon Video')).toBeInTheDocument()
    expect(document.querySelectorAll('img.watch-provider-logo')).toHaveLength(0)
  })

  it('ロゴの読み込みに失敗した場合も名称のみの表示へ落とす', () => {
    renderList([flatrateGroup])

    const logos = document.querySelectorAll('img.watch-provider-logo')
    fireEvent.error(logos[0])

    expect(document.querySelectorAll('img.watch-provider-logo')).toHaveLength(1)
    expect(screen.getByText('Netflix')).toBeInTheDocument()
  })

  it('出典表示を常に含む', () => {
    renderList([flatrateGroup])

    expect(screen.getByText('情報提供: TMDB / JustWatch')).toBeInTheDocument()
  })

  it('視聴ページ URL があれば新しいタブで開く遷移操作を表示する', () => {
    renderList([flatrateGroup], 'https://www.themoviedb.org/movie/550/watch?locale=JP')

    const link = screen.getByRole('link', { name: /視聴ページを開く/ })
    expect(link).toHaveAttribute('href', 'https://www.themoviedb.org/movie/550/watch?locale=JP')
    expect(link).toHaveAttribute('target', '_blank')
    expect(link).toHaveAttribute('rel', 'noopener noreferrer')
    const netflix = screen.getByRole('link', { name: 'Netflixの配信情報（TMDB）' })
    expect(netflix).toHaveAttribute('href', 'https://www.themoviedb.org/movie/550/watch?locale=JP')
    expect(netflix).toHaveAttribute('rel', 'noopener noreferrer')
    expect(netflix).not.toHaveTextContent('見放題')
  })

  it('視聴ページ URL が null なら遷移操作を出さずサービス一覧は表示する', () => {
    renderList([flatrateGroup], null)

    expect(screen.queryByRole('link')).not.toBeInTheDocument()
    expect(screen.getByText('Netflix')).toBeInTheDocument()
    expect(screen.getByText('情報提供: TMDB / JustWatch')).toBeInTheDocument()
  })
})

