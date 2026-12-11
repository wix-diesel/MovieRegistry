// アプリロール名。Firebase のアプリロール値と一致させる。
export const APP_ROLES = {
  user: 'User',
  writer: 'Writer',
  admin: 'Admin',
} as const

export type AppRole = (typeof APP_ROLES)[keyof typeof APP_ROLES]

// 参照権限（User / Writer / Admin のいずれか）
export const READER_ROLES: readonly string[] = [APP_ROLES.user, APP_ROLES.writer, APP_ROLES.admin]

// 編集権限（Writer / Admin のいずれか）
export const WRITER_ROLES: readonly string[] = [APP_ROLES.writer, APP_ROLES.admin]

// 管理者権限（Admin のみ）
export const ADMIN_ROLES: readonly string[] = [APP_ROLES.admin]

// 保持ロールのいずれかが許可ロールに含まれるか判定する
export const hasAnyRole = (roles: readonly string[], allowed: readonly string[]): boolean =>
  roles.some((role) => allowed.includes(role))
