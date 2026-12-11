export interface MovieSummary {
  id: number
  title: string
  originalTitle: string
  releasedDate: string
  mainImageUrl: string | null
  createdAt?: string | null
  runtimeMinutes?: number | null
  reviewScore?: number | null
  // TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
  tmdbReviewScore?: number | null
  owned?: boolean
}

export interface MovieCardItem {
  id: number
  title: string
  posterUrl: string | null
  releasedYear: number | null
  runtime: number | null
  isOwned: boolean
}

export interface MoviesList {
  page: number
  totalPage: number
  totalResults: number
  results: MovieSummary[]
}

export interface MovieDetail {
  id: number
  title: string
  originalTitle: string
  releasedDate: string
  overview: string
  mainImageUrl: string | null
  runtime: number | null
  productionCountries: string[]
  languages: string[]
  productionYear: string
  directorNames: string[]
  castMembers: MovieCastMember[]
  staffMembers: MovieStaffMember[]
  images: MovieImage[]
  series: MovieSeriesRef[]
  externalLinkUrl: string | null
  externalLinks: MovieExternalLink[]
  tags: MovieTagRef[]
  // TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
  tmdbReviewScore: number | null
  // TMDB のレビュースコアの投票数。未取得または投票なしの場合は null
  tmdbVoteCount: number | null
  // IMDb のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
  imdbReviewScore: number | null
  // IMDb のレビュースコアの投票数。未取得または投票なしの場合は null
  imdbVoteCount: number | null
  // 提供形態ごとにグループ化・整列済みの配信サービス。未取得・配信なしの場合は空配列
  watchProviders: MovieWatchProviderGroup[]
  // TMDB の視聴ページ URL。取得できていない場合は null
  watchPageUrl: string | null
}

export interface MovieExternalReviewScores {
  tmdbReviewScore: number | null
  tmdbVoteCount: number | null
  imdbReviewScore: number | null
  imdbVoteCount: number | null
}

export interface MovieWatchProviderSection {
  watchProviders: MovieWatchProviderGroup[]
  watchPageUrl: string | null
}

// 配信サービス 1 件分の表示情報
export interface MovieWatchProvider {
  providerId: number
  name: string
  // ロゴの絶対 URL。取得できない場合は null
  logoUrl: string | null
}

// 提供形態ごとにまとめた配信サービスのグループ
export interface MovieWatchProviderGroup {
  // TMDB の提供形態キー（flatrate / free / ads / rent / buy / それ以外）
  offerType: string
  // 日本語の表示ラベル。未知のキーはキー名そのもの
  label: string
  providers: MovieWatchProvider[]
}

// 映画に割り当てられたタグへの参照
export interface MovieTagRef {
  id: number
  name: string
}

// 映画詳細に表示するシリーズへの参照（リンク用）
export interface MovieSeriesRef {
  id: number
  name: string
}

export interface MovieExternalLink {
  providerKey: string
  providerLabel: string
  url: string
}

export interface MovieImage {
  processingStatus?: string
  processingError?: string | null
  id: string
  url: string
  altText: string
  description: string | null
}

export interface MovieCastMember {
  personId: number
  personName: string
  roleName: string
  personImageUrl: string | null
}

export interface MovieStaffMember {
  personId: number
  personName: string
  jobName: string
  personImageUrl: string | null
}

export interface MovieOwnership {
  userId: string
  movieId: number
  memo: string
  updatedAt: string | null
}

export interface MovieWishlist {
  userId: string
  movieId: number
  createdAt: string | null
}

export interface MovieReview {
  userId: string
  movieId: number
  rating: number
}

export interface MovieListItem {
  id: number
  title: string
  originalTitle?: string
  releasedYearDisplay: string
  runtimeDisplay: string
  thumbnailUrl: string | null
  reviewScoreDisplay: string
  // 小数第1位まで整形した TMDB スコア（例: '8.5'）。未取得の場合は null
  tmdbScoreDisplay: string | null
  owned: boolean
}

export interface MovieListPageResult {
  page: number
  totalPage: number
  totalResults: number
  results: MovieListItem[]
}

export interface MovieListQuery {
  page: number
  take: number
  queryText?: string | null
  sortSelection?: string | null
  sortDirection?: 'asc' | 'desc'
  ownedOnly?: boolean
  wishlistOnly?: boolean
  // 指定した場合、そのタグが付与された映画のみを取得する
  tagId?: number | null
}

// 編集ページ用の未加工映画詳細（表示用加工を行わない生値を保持する）
export interface MovieEditDetail {
  id: number
  title: string
  originalTitle: string
  releasedDate: string
  runtime: number | null
  countries: string[]
  languages: string[]
  genres: { id: number; name: string }[]
  series: MovieSeriesRef[]
  overview: string
  images: MovieImage[]
  castCredits: MovieEditCastCredit[]
  crewCredits: MovieEditCrewCredit[]
  externalIds: MovieEditExternalId[]
  tags: MovieTagRef[]
}

export interface MovieEditCastCredit {
  personId: number
  personName: string
  personImageUrl: string | null
  characterName: string
}

export interface MovieEditCrewCredit {
  personId: number
  personName: string
  personImageUrl: string | null
  job: string
}

export interface MovieEditExternalId {
  id: number
  provider: string
  externalId: string
}
