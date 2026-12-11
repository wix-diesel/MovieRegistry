import type { SyntheticEvent } from 'react'

/** 画像が読み込めなかった場合に表示する代替画像 */
export const NO_IMAGE_SRC = '/no-image.svg'

/**
 * <img> の読み込み失敗時に代替画像へ差し替える。
 * onError にそのまま渡して使う。
 */
export const handleImageError = (event: SyntheticEvent<HTMLImageElement>) => {
  const image = event.currentTarget

  // 代替画像自体が読み込めない場合に onError が繰り返し発火するのを防ぐ
  if (new URL(image.src, window.location.href).pathname === NO_IMAGE_SRC) {
    return
  }

  image.src = NO_IMAGE_SRC
}

// 画像アップロードの制約（バックエンドの許可リスト・上限と揃える）
export const ALLOWED_IMAGE_TYPES = [
  'image/jpeg',
  'image/png',
  'image/bmp',
  'image/webp',
] as const

export const MAX_IMAGE_FILE_SIZE = 10 * 1024 * 1024

/** <input type="file"> の accept 属性値。許可タイプから生成する */
export const IMAGE_ACCEPT = ALLOWED_IMAGE_TYPES.join(',')

// 判定用の Set はモジュール内に閉じ、外部から書き換えられないようにする
const allowedImageTypes: ReadonlySet<string> = new Set(ALLOWED_IMAGE_TYPES)

/** 画像ファイルが制約を満たさない理由 */
export type ImageFileIssue = 'unsupported-type' | 'too-large'

/**
 * 画像ファイルが制約を満たすか判定する。
 * 問題がなければ null を返す。
 */
export const checkImageFile = (file: File): ImageFileIssue | null => {
  if (!allowedImageTypes.has(file.type)) {
    return 'unsupported-type'
  }

  if (file.size > MAX_IMAGE_FILE_SIZE) {
    return 'too-large'
  }

  return null
}

/**
 * 画像ファイルを検証し、問題があれば表示用メッセージを返す。
 * 問題がなければ null を返す。
 */
export const validateImageFile = (file: File): string | null => {
  switch (checkImageFile(file)) {
    case 'unsupported-type':
      return `非対応のファイル形式です（${file.type}）。jpeg/png/bmp/webp のみ対応しています。`
    case 'too-large':
      return 'ファイルサイズが 10 MB を超えています。'
    default:
      return null
  }
}
