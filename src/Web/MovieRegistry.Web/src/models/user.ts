/** UserManager.API から返却されるユーザー情報 */
export interface CurrentUser {
  userId: string
  email: string
  userName: string
  thumbnailUrl: string | null
  role?: string
  status?: string
  claimsSync?: { desiredVersion: number | null; syncedVersion: number | null; status: string }
}

/** ユーザー設定フォームの入力 */
export interface UserSettingsInput {
  userName: string
  email: string
}
