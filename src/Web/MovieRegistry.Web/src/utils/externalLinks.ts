// 外部サービスへのリンク生成。映画詳細・人物詳細で共通に使用する

import {
  HIDDEN_EXTERNAL_LINK_PROVIDER_KEYS,
  externalProviderKeyToLabel,
  normalizeExternalProviderKey,
} from '../constants/movieEditOptions'

export interface ExternalLink {
  providerKey: string
  providerLabel: string
  url: string
}

// リンク先の種別。同じプロバイダーでも作品と人物で URL の形式が異なる
export type ExternalLinkKind = 'movie' | 'person'

// Wikipedia の商標画像は Wikipedia に直接リンクする場合に使用する。
export const isWikipediaLink = ({ providerKey, url }: ExternalLink): boolean => {
  if (providerKey !== 'wikipedia') {
    return false
  }

  try {
    const { hostname } = new URL(url)
    return hostname === 'wikipedia.org' || hostname.endsWith('.wikipedia.org')
  } catch {
    return false
  }
}

const toText = (value: unknown): string => (typeof value === 'string' ? value : '')

const isHttpUrl = (value: string): boolean => {
  try {
    const parsed = new URL(value)
    return parsed.protocol === 'http:' || parsed.protocol === 'https:'
  } catch {
    return false
  }
}

// Url が未設定の外部 ID 用に、プロバイダー ID から URL を組み立てる。
// 組み立てられないプロバイダーは null を返し、リンクとして表示しない
const buildFallbackExternalUrl = (
  providerKey: string,
  externalId: string,
  kind: ExternalLinkKind,
): string | null => {
  const trimmedExternalId = externalId.trim()
  if (!trimmedExternalId) {
    return null
  }

  const encodedId = encodeURIComponent(trimmedExternalId)
  const isMovie = kind === 'movie'

  switch (providerKey) {
    case 'tmdb':
      return isMovie
        ? `https://www.themoviedb.org/movie/${encodedId}`
        : `https://www.themoviedb.org/person/${encodedId}`
    case 'imdb':
      return isMovie
        ? `https://www.imdb.com/title/${encodedId}/`
        : `https://www.imdb.com/name/${encodedId}/`
    case 'unext':
      return `https://video.unext.jp/title/${encodedId}`
    case 'letterboxd':
      return `https://letterboxd.com/film/${encodedId}/`
    case 'wikidata':
      return `https://www.wikidata.org/wiki/${encodedId}`
    case 'allcinema':
      return isMovie
        ? `https://www.allcinema.net/cinema/${encodedId}`
        : `https://www.allcinema.net/person/${encodedId}`
    case 'allmovie':
      return isMovie
        ? `https://www.allmovie.com/movie/-${encodedId}`
        : `https://www.allmovie.com/artist/${encodedId}`
    default:
      // Wikipedia・Rotten Tomatoes・Metacritic は ID から一意に URL を決められないため、
      // 保存済みの Url を持つものだけをリンクとして扱う
      return null
  }
}

// 外部 ID の配列を表示用のリンク一覧へ変換する。
// Url が有効ならそれを優先し、なければプロバイダー ID から組み立てる
export const toExternalLinks = (value: unknown, kind: ExternalLinkKind): ExternalLink[] => {
  if (!Array.isArray(value)) {
    return []
  }

  const links: ExternalLink[] = []

  for (const raw of value) {
    if (!raw || typeof raw !== 'object') {
      continue
    }

    const item = raw as Record<string, unknown>
    const providerKey = normalizeExternalProviderKey(item.provider)

    if (HIDDEN_EXTERNAL_LINK_PROVIDER_KEYS.includes(providerKey)) {
      continue
    }

    const providerLabel = externalProviderKeyToLabel(providerKey)

    const rawUrl = toText(item.url).trim()
    const externalId = toText(item.externalId).trim()
    const url =
      (rawUrl && isHttpUrl(rawUrl) ? rawUrl : null) ??
      buildFallbackExternalUrl(providerKey, externalId, kind)

    if (!url) {
      continue
    }

    if (links.some((existing) => existing.providerKey === providerKey && existing.url === url)) {
      continue
    }

    links.push({
      providerKey,
      providerLabel,
      url,
    })
  }

  return links
}
