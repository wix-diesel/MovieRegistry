import React from 'react'
import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import { PersonHero } from '../../../src/components/main/PersonHero'
import type { PersonDetail } from '../../../src/models/personDetail'

const buildPerson = (): PersonDetail => ({
  id: 1,
  name: 'テスト人物',
  englishName: 'Test Person',
  gender: 'Male',
  birthday: '1980-01-01',
  deathDate: null,
  biography: '説明',
  primaryImageUrl: null,
  imageUrls: [],
  externalLinks: [],
  tags: [
    { id: 5, name: 'ベテラン' },
    { id: 8, name: '主演' },
  ],
})

describe('PersonHero のタグ表示', () => {
  it('タグをクリックするとタグ別人物一覧へ遷移するリンクを表示する', () => {
    render(
      <MemoryRouter>
        <PersonHero person={buildPerson()} roleLabel="俳優" />
      </MemoryRouter>,
    )

    expect(screen.getByRole('link', { name: 'ベテラン' })).toHaveAttribute(
      'href',
      '/tags/5/persons',
    )
    expect(screen.getByRole('link', { name: '主演' })).toHaveAttribute('href', '/tags/8/persons')
  })

  it('タグが無い場合はタグリンクを表示しない', () => {
    render(
      <MemoryRouter>
        <PersonHero person={{ ...buildPerson(), tags: [] }} roleLabel="俳優" />
      </MemoryRouter>,
    )

    expect(screen.queryByRole('link', { name: 'ベテラン' })).not.toBeInTheDocument()
  })
})

