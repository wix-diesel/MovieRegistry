import { describe, expect, it } from 'vitest'
import { parseOwnershipIds } from '../../src/utils/parseOwnershipIds'

describe('所有登録用のID入力', () => {
  it('空白・空要素・CRLFを除去し、大きなIDの文字列を保持する', () => {
    expect(parseOwnershipIds(' 9007199254740993,\r\n\n 2, ', 'Registry')).toEqual([
      { inputIndex: 0, source: 'Registry', id: '9007199254740993' },
      { inputIndex: 1, source: 'Registry', id: '2' },
    ])
  })
  it('混在は接頭辞で区別し、接頭辞なしの数値から種別を推測しない', () => {
    expect(parseOwnershipIds('registry:1, TMDB: 550\nimdb:tt0133093\n123', 'Mixed')).toEqual([
      { inputIndex: 0, source: 'registry', id: '1' },
      { inputIndex: 1, source: 'TMDB', id: '550' },
      { inputIndex: 2, source: 'imdb', id: 'tt0133093' },
      { inputIndex: 3, source: '', id: '123' },
    ])
  })
})
