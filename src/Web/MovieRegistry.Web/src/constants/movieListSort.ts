const MOVIE_METADATA_SORT_OPTIONS = [
  { value: 'release', label: '公開年' },
  { value: 'title', label: '作品名' },
  { value: 'score', label: '評価' },
]

export const MOVIE_SORT_OPTIONS = [
  { value: 'default', label: '標準' },
  { value: 'registration', label: '登録順' },
  ...MOVIE_METADATA_SORT_OPTIONS,
]

export const OWNED_SORT_OPTIONS = [
  { value: 'registration', label: '登録順' },
  ...MOVIE_METADATA_SORT_OPTIONS,
]

export const WISHLIST_SORT_OPTIONS = [
  { value: 'wishlistedAt', label: 'ほしい登録日' },
  ...MOVIE_METADATA_SORT_OPTIONS,
]
