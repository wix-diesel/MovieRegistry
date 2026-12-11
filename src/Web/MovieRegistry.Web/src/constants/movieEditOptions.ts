// 映画編集ページで使用する固定の選択肢定義

// スタッフのポジション選択肢（UI 表示名 ⇔ バックエンド CreditRole 値の固定マップ）
// バックエンドに定義済みの全 Crew ロール（Cast を除く7種）を対象とし、
// 表示名は MovieCollector.Shared.Enums.CreditRole の定義名に揃える
export interface PositionOption {
  label: string
  role: string
}

export const POSITION_OPTIONS: readonly PositionOption[] = [
  { label: 'Director', role: 'Director' },
  { label: 'Producer', role: 'Producer' },
  { label: 'Writer', role: 'Writer' },
  { label: 'Cinematographer', role: 'Cinematographer' },
  { label: 'Editor', role: 'Editor' },
  { label: 'Composer', role: 'Composer' },
  { label: 'Costume Designer', role: 'CostumeDesigner' },
] as const

// CreditRole 値から UI 表示名を取得する（未定義の値はそのまま返す）
export const creditRoleToLabel = (role: string): string => {
  const matched = POSITION_OPTIONS.find(
    (option) => option.role.toLowerCase() === role.trim().toLowerCase(),
  )
  return matched ? matched.label : role
}

// 外部メタデータのサービス種別選択肢（UI 表示名 ⇔ バックエンド ExternalProvider 値）
export interface ExternalProviderOption {
  label: string
  value: string
  key: string
}

// バックエンドの MovieCollector.Shared.Enums.ExternalProvider に定義された
// 全プロバイダー（Unknown を除く）を列挙順に揃える
export const EXTERNAL_PROVIDER_OPTIONS: readonly ExternalProviderOption[] = [
  { label: 'TMDB', value: 'Tmdb', key: 'tmdb' },
  { label: 'IMDb', value: 'Imdb', key: 'imdb' },
  { label: 'Netflix', value: 'Netflix', key: 'netflix' },
  { label: 'Prime Video', value: 'Amazon', key: 'amazon' },
  { label: 'U-NEXT', value: 'UNext', key: 'unext' },
  { label: 'Apple TV+', value: 'Apple', key: 'apple' },
  { label: 'Disney+', value: 'Disney', key: 'disney' },
  { label: 'DMM', value: 'Dmm', key: 'dmm' },
  { label: 'Letterboxd', value: 'Letterboxd', key: 'letterboxd' },
  { label: 'Wikidata', value: 'Wikidata', key: 'wikidata' },
  { label: 'Wikipedia', value: 'Wikipedia', key: 'wikipedia' },
  { label: 'allcinema', value: 'Allcinema', key: 'allcinema' },
  { label: 'オールムービー', value: 'AllMovie', key: 'allmovie' },
  { label: 'Rotten Tomatoes', value: 'RottenTomatoes', key: 'rottentomatoes' },
  { label: 'Metacritic', value: 'Metacritic', key: 'metacritic' },
] as const

// 詳細ページのリンク一覧に出さないプロバイダー。
// Wikidata は他の外部 ID を解決するための基点であり、閲覧用のリンクではない
export const HIDDEN_EXTERNAL_LINK_PROVIDER_KEYS: readonly string[] = ['wikidata'] as const

// プロバイダーキー → 表示名の対応表（EXTERNAL_PROVIDER_OPTIONS から導出）
const EXTERNAL_PROVIDER_LABELS: Readonly<Record<string, string>> = Object.fromEntries(
  EXTERNAL_PROVIDER_OPTIONS.map((option) => [option.key, option.label]),
)

// プロバイダーキーから表示名を取得する（未定義のキーは大文字化して返す）
export const externalProviderKeyToLabel = (key: string): string =>
  EXTERNAL_PROVIDER_LABELS[key.trim().toLowerCase()] ?? key.toUpperCase()

// 映画画像の種別選択肢（値は Image.Description に保存される "poster" / "backdrop" と一致させる）
export interface ImageTypeOption {
  label: string
  value: string
}

export const IMAGE_TYPE_OPTIONS: readonly ImageTypeOption[] = [
  { label: '種別なし', value: '' },
  { label: 'Poster', value: 'poster' },
  { label: 'Backdrop', value: 'backdrop' },
] as const

// ExternalProvider 列挙値（数値）→ プロバイダーキーの対応表
// Unknown=0 を除く列挙子は EXTERNAL_PROVIDER_OPTIONS と同じ順序のため index+1 で対応する
const EXTERNAL_PROVIDER_KEY_BY_NUMBER: Readonly<Record<number, string>> =
  Object.fromEntries(
    EXTERNAL_PROVIDER_OPTIONS.map((option, index) => [index + 1, option.key]),
  )

// バックエンドの provider 値（数値 enum / 文字列 enum 名 / キー）をプロバイダーキーに正規化する。
// プロバイダーキーは列挙子名を小文字化したものと一致するため、文字列は小文字化で正規化できる。
export const normalizeExternalProviderKey = (value: unknown): string => {
  if (typeof value === 'number' && Number.isFinite(value)) {
    return EXTERNAL_PROVIDER_KEY_BY_NUMBER[value] ?? 'external'
  }

  const text = typeof value === 'string' ? value.trim().toLowerCase() : ''
  return text || 'external'
}
