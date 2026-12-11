export interface SeriesListItem {
  id: number
  name: string
  thumbnailUrl: string | null
}

export interface SeriesDetail {
  id: number
  name: string
  description: string | null
  /** ポスター画像（縦長） */
  posterUrl: string | null
  /** 背景画像（横長） */
  backdropUrl: string | null
  movieCount: number
}

/** シリーズに登録できる画像の種別 */
export type SeriesImageType = 'poster' | 'backdrop'

/** シリーズの作成・更新時に送信する入力値 */
export interface SeriesSaveInput {
  name: string
  description: string | null
  // 更新は全項目置換のため、画像を消さないよう現在の URL をそのまま送り返す
  posterUrl: string | null
  backdropUrl: string | null
  movieIds?: number[]
}

export interface SeriesListPageState {
  items: SeriesListItem[]
  allItems: SeriesListItem[]
  currentPage: number
  pageSize: number
  totalResults: number
  totalPages: number
  pageNumberWindow: number[]
  sortBy: 'createdAt' | 'name'
  sortOrder: 'asc' | 'desc'
  loading: boolean
  errorMessage: string | null
}

export interface SeriesListQuery {
  sortBy: 'createdAt' | 'name'
  queryText?: string | null
}
