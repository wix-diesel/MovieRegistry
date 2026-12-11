export interface PersonSummary {
  id: number
  name: string
  englishName: string | null
  primaryImageUrl: string | null
  reviewScore: number | null
  createdAt: string
}

export interface PersonListItem {
  id: number
  name: string
  englishName: string | null
  primaryImageUrl: string | null
  reviewScore: number | null
  createdAt: string
}

export interface PersonsList {
  page: number
  totalPage: number
  totalResults: number
  results: PersonSummary[]
}

export interface PersonListPageResult {
  page: number
  totalPage: number
  totalResults: number
  results: PersonListItem[]
}

export interface PersonListQuery {
  page: number
  take: number
  queryText?: string | null
  sortSelection?: string | null
  sortDirection?: 'asc' | 'desc'
  // 指定した場合、そのタグが付与された人物のみを取得する
  tagId?: number | null
}

export interface PersonDetail {
  id: number
  name: string
  englishName: string | null
  biography: string
  primaryImageUrl: string | null
}

// スタッフ・キャスト追加ダイアログの人物検索候補
export interface PersonSearchCandidate {
  id: number
  name: string
  primaryImageUrl: string | null
}
