import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { Footer } from '../components/main/Footer'
import { useUserProfile } from '../contexts/UserProfileContext'
import { buildPageTitle } from '../config/appConfig'
import { getDashboardStats } from '../services/dashboardService'
import type { DashboardStats } from '../services/dashboardService'
import { handleImageError } from '../constants/image'
import '../styles/collection.css'
import '../styles/dashboard-page.css'

export const DashboardPage = () => {
  const { logout, accountName } = useAuth()
  const { user } = useUserProfile()
  const [stats, setStats] = useState<DashboardStats | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    document.title = buildPageTitle('ダッシュボード')

    let cancelled = false

    void (async () => {
      try {
        const result = await getDashboardStats()
        if (!cancelled) {
          setStats(result)
        }
      } catch (loadError) {
        if (!cancelled) {
          setError(
            loadError instanceof Error
              ? loadError.message
              : 'ダッシュボード情報の取得に失敗しました。',
          )
        }
      } finally {
        if (!cancelled) {
          setLoading(false)
        }
      }
    })()

    return () => {
      cancelled = true
    }
  }, [])

  const displayName = user?.userName ?? accountName ?? ''
  const thumbnailUrl = user?.thumbnailUrl

  const statItems = [
    { path: '/owned', label: '所有映画', value: stats?.ownedMovieCount },
    { path: '/movies', label: 'レビュー', value: stats?.reviewCount },
    { path: '/wishlist', label: 'ほしい映画', value: stats?.wishlistCount },
  ]

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar
        activeKey="dashboard"
        accountName={displayName}
        onLogout={logout}
      />

      <main id="main-content" tabIndex={-1} className="theater-width collection-main collection-main-narrow">
        <header className="collection-heading">
          <h1 className="theater-title">ダッシュボード</h1>
          <Link className="theater-button" to="/user-settings">プロフィール設定</Link>
        </header>
        <section className="theater-panel dashboard-collection" aria-label="コレクションの内訳">
          <div className="dashboard-identity">
            <div className="dashboard-portrait">
              {thumbnailUrl ? (
                <img src={thumbnailUrl} alt={displayName || 'プロフィール'} onError={handleImageError} />
              ) : (
                <span className="material-symbols-outlined" aria-hidden="true">person</span>
              )}
            </div>
            {displayName && <h2>{displayName}</h2>}
          </div>

          {loading && <p className="collection-muted" role="status">ダッシュボードを読み込み中...</p>}
          {error && <p className="collection-error" role="alert">{error}</p>}

          <div className="dashboard-stats" aria-label="コレクションの件数" aria-busy={loading}>
            {statItems.map(({ path, label, value }) => (
              <Link to={path} className="dashboard-stat" key={path}>
                <span className="dashboard-stat-label">{label}</span>
                <strong className="dashboard-stat-value">{value?.toLocaleString('ja-JP') ?? '—'}</strong>
              </Link>
            ))}
          </div>
        </section>
      </main>
      <Footer />
    </div>
  )
}
