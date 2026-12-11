import type { ExternalLink } from '../utils/externalLinks'

export interface PersonImage {
  processingStatus?: string
  processingError?: string | null
  id: number
  url: string
}

// 人物に割り当てられたタグへの参照
export interface PersonTagRef {
  id: number
  name: string
}

export interface PersonDetail {
  id: number
  name: string
  englishName: string | null
  gender: string | null
  birthday: string | null
  deathDate: string | null
  biography: string
  primaryImageUrl: string | null
  imageUrls: PersonImage[]
  tags: PersonTagRef[]
  // 外部サービスへのリンク（Wikipedia / allcinema / オールムービー ほか）
  externalLinks: ExternalLink[]
}

interface ImageUrlItem {
  id?: number
  path: string
}

export interface PersonUpdateRequest {
  id: number
  name: string
  englishName: string | null
  birthday: string | null
  gender: string
  biography: string
  imageUrls: ImageUrlItem[]
  // 省略した場合はバックエンドが既存のタグ割り当てを保持する（空配列は全解除）
  tagIds?: number[]
}

// 新規作成時は ID が未採番のため、更新リクエストから id を除いた形とする
export type PersonCreateRequest = Omit<PersonUpdateRequest, 'id'>

export interface PersonCastMovieCredit {
  movieId: number
  movieTitle: string
  movieOriginalTitle: string
  movieImageUrl: string | null
  characterName: string
  releaseYear: number | null
  reviewScore: number | null
  owned: boolean
}

export interface PersonCrewMovieCredit {
  movieId: number
  movieTitle: string
  movieOriginalTitle: string
  movieImageUrl: string | null
  job: string
  releaseYear: number | null
  reviewScore: number | null
  owned: boolean
}

export interface PersonMovieCredits {
  cast: PersonCastMovieCredit[]
  crew: PersonCrewMovieCredit[]
}

export interface UserPersonReview {
  userId: string
  personId: number
  rating: number
  internalNote: string | null
}

export interface UpsertUserPersonReview {
  rating: number
  internalNote?: string | null
}
