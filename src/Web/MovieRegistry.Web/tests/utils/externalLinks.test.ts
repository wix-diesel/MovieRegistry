import { describe, expect, it } from 'vitest'
import { toExternalLinks } from '../../src/utils/externalLinks'

describe('toExternalLinks', () => {
  it('保存済みの Url をそのままリンクとして使う', () => {
    const links = toExternalLinks(
      [
        {
          provider: 'Wikipedia',
          externalId: 'ショーシャンクの空に',
          url: 'https://ja.wikipedia.org/wiki/%E3%82%B7%E3%83%A7%E3%83%BC%E3%82%B7%E3%83%A3%E3%83%B3%E3%82%AF%E3%81%AE%E7%A9%BA%E3%81%AB',
        },
      ],
      'movie',
    )

    expect(links).toHaveLength(1)
    expect(links[0].providerKey).toBe('wikipedia')
    expect(links[0].providerLabel).toBe('Wikipedia')
    expect(links[0].url).toContain('ja.wikipedia.org')
  })

  it('数値の provider をプロバイダーキーへ変換する', () => {
    const links = toExternalLinks(
      [
        { provider: 12, externalId: '10909', url: '' },
        { provider: 14, externalId: 'm/shawshank_redemption', url: 'https://www.rottentomatoes.com/m/shawshank_redemption' },
      ],
      'movie',
    )

    expect(links.map((link) => link.providerKey)).toEqual(['allcinema', 'rottentomatoes'])
    expect(links[0].url).toBe('https://www.allcinema.net/cinema/10909')
  })

  it('Wikidata は閲覧用リンクではないため一覧に含めない', () => {
    const links = toExternalLinks(
      [{ provider: 'Wikidata', externalId: 'Q172241', url: 'https://www.wikidata.org/wiki/Q172241' }],
      'movie',
    )

    expect(links).toHaveLength(0)
  })

  it('Url が無い場合は人物向けの URL を組み立てる', () => {
    const links = toExternalLinks(
      [
        { provider: 'Imdb', externalId: 'nm0000151', url: '' },
        { provider: 'Allcinema', externalId: '30503', url: '' },
        { provider: 'AllMovie', externalId: 'p90514', url: '' },
      ],
      'person',
    )

    expect(links.map((link) => link.url)).toEqual([
      'https://www.imdb.com/name/nm0000151/',
      'https://www.allcinema.net/person/30503',
      'https://www.allmovie.com/artist/p90514',
    ])
  })

  it('Url が無く ID から URL を決められないプロバイダーは除外する', () => {
    const links = toExternalLinks(
      [
        { provider: 'Metacritic', externalId: 'movie/the-shawshank-redemption', url: '' },
        { provider: 'Wikipedia', externalId: '記事', url: '' },
      ],
      'movie',
    )

    expect(links).toHaveLength(0)
  })

  it('http/https 以外の Url は採用しない', () => {
    const links = toExternalLinks(
      [{ provider: 'Wikipedia', externalId: '記事', url: 'javascript:alert(1)' }],
      'movie',
    )

    expect(links).toHaveLength(0)
  })
})
