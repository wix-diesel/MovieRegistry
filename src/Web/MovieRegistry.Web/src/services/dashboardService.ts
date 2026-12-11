import { httpClient } from './httpClient'

export interface DashboardStats {
  ownedMovieCount: number
  wishlistCount: number
  reviewCount: number
}

/** GET /users/me/dashboard/stats — ダッシュボード統計情報を取得する */
export const getDashboardStats = (): Promise<DashboardStats> =>
  httpClient.get<DashboardStats>('/users/me/dashboard/stats')
