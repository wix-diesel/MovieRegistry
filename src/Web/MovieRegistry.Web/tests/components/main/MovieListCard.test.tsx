import React from 'react'
import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import type { MovieListItem } from '../../../src/models/movie'
import { MovieListCard } from '../../../src/components/main/MovieListCard'

const buildItem = (overrides: Partial<MovieListItem> = {}): MovieListItem => ({
  id: 7,
  title: 'テスト映画',
  releasedYearDisplay: '2026',
  runtimeDisplay: '120 min',
  thumbnailUrl: null,
  reviewScoreDisplay: '4.0',
  tmdbScoreDisplay: null,
  owned: false,
  ...overrides,
})

const renderCard = (item: MovieListItem) =>
  render(
    <MemoryRouter>
      <MovieListCard item={item} detailPath={`/movies/${item.id}`} />
    </MemoryRouter>,
  )

describe('MovieListCard の TMDB スコア表示', () => {
  it('スコアがある場合はカード本文に出典ラベル付きで表示する', () => {
    renderCard(buildItem({ tmdbScoreDisplay: '8.5' }))

    expect(screen.getByText('TMDB 8.5')).toBeInTheDocument()
  })

  it('整数スコアは小数第1位まで表示する', () => {
    renderCard(buildItem({ tmdbScoreDisplay: '8.0' }))

    expect(screen.getByText('TMDB 8.0')).toBeInTheDocument()
  })

  it('スコアが null の場合は表示要素も区切り文字も増やさず他の情報は表示する', () => {
    renderCard(buildItem())

    expect(screen.getByText('テスト映画')).toBeInTheDocument()
    expect(screen.getByText('2026')).toBeInTheDocument()
    expect(screen.getByText('120 min')).toBeInTheDocument()
    expect(screen.queryByText(/TMDB/)).not.toBeInTheDocument()
    // 区切り文字は公開年と上映時間の間の 1 つだけ
    expect(screen.getAllByText('•')).toHaveLength(1)
  })

  it('ポスター上の星バッジにはマイ評価を表示したままにする', () => {
    renderCard(buildItem({ tmdbScoreDisplay: '8.5', reviewScoreDisplay: '4.0' }))

    const badge = screen.getByLabelText('review score')
    expect(badge).toHaveTextContent('4.0')
    expect(badge).not.toHaveTextContent('8.5')
  })
})
