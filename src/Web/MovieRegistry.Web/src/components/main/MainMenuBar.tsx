import { useEffect, useId, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { useAnnouncements } from '../../announcements/AnnouncementProvider'
import { unreadAnnouncements } from '../../announcements/indexData'
import { useUserProfile } from '../../contexts/UserProfileContext'
import { APP_TITLE } from '../../config/appConfig'
import { handleImageError } from '../../constants/image'
import '../../styles/site-header.css'

export interface MainMenuItem {
  key: string
  label: string
  to?: string
  href?: string
}

interface MainMenuBarProps {
  activeKey: string
  accountName: string | null
  searchText?: string
  onSearchTextChange?: (value: string) => void
  onLogout: () => Promise<void>
  menuItems?: MainMenuItem[]
  onSettingsClick?: () => void
}

const DEFAULT_MENU_ITEMS: MainMenuItem[] = [
  { key: 'top', label: 'トップ', to: '/top' },
  { key: 'movies', label: '映画', to: '/movies' },
  { key: 'series', label: 'シリーズ', to: '/series' },
  { key: 'people', label: '人物', to: '/people' },
  { key: 'wishlist', label: 'ほしい', to: '/wishlist' },
  { key: 'owned', label: '所有', to: '/owned' },
  { key: 'dashboard', label: 'ダッシュボード', to: '/dashboard' },
]

export const MainMenuBar = ({
  activeKey,
  accountName,
  searchText,
  onSearchTextChange,
  onLogout,
  menuItems = DEFAULT_MENU_ITEMS,
  onSettingsClick,
}: MainMenuBarProps) => {
  const { user } = useUserProfile()
  const { published, read, refresh } = useAnnouncements()
  const unread = unreadAnnouncements(published, read)
  const displayName = user?.userName ?? accountName
  const [query, setQuery] = useState('')
  const [openPanel, setOpenPanel] = useState<'navigation' | 'account' | 'search' | null>(null)
  const headerRef = useRef<HTMLElement>(null)
  const navigationButton = useRef<HTMLButtonElement>(null)
  const accountButton = useRef<HTMLButtonElement>(null)
  const searchButton = useRef<HTMLButtonElement>(null)
  const searchInput = useRef<HTMLInputElement>(null)
  const navigationId = useId()
  const searchId = useId()
  const accountId = useId()
  const navigate = useNavigate()
  const { key: locationKey } = useLocation()

  useEffect(() => {
    const timer = window.setTimeout(() => {
      refresh()
      setOpenPanel(null)
    }, 0)
    return () => window.clearTimeout(timer)
  }, [locationKey, refresh])

  useEffect(() => {
    if (!openPanel) return

    if (openPanel === 'search') searchInput.current?.focus()

    const dismissOutside = (event: PointerEvent) => {
      if (event.target instanceof Node && !headerRef.current?.contains(event.target)) {
        setOpenPanel(null)
      }
    }
    const dismissWithEscape = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.defaultPrevented) return
      setOpenPanel(null)
      const triggers = { navigation: navigationButton, account: accountButton, search: searchButton }
      const trigger = triggers[openPanel]
      trigger.current?.focus()
    }
    document.addEventListener('pointerdown', dismissOutside)
    document.addEventListener('keydown', dismissWithEscape)
    return () => {
      document.removeEventListener('pointerdown', dismissOutside)
      document.removeEventListener('keydown', dismissWithEscape)
    }
  }, [openPanel])

  const openSettings = () => {
    setOpenPanel(null)
    if (onSettingsClick) onSettingsClick()
    else void navigate('/settings')
  }

  const currentQuery = searchText ?? query

  return (
    <header
      className="site-header"
      ref={headerRef}
      onBlur={(event) => {
        if (event.relatedTarget && !event.currentTarget.contains(event.relatedTarget)) setOpenPanel(null)
      }}
    >
      <div className="theater-width site-header-inner">
        <button
          type="button"
          className="theater-icon-button site-menu-button"
          ref={navigationButton}
          aria-label="メニュー"
          aria-controls={navigationId}
          aria-expanded={openPanel === 'navigation'}
          onClick={() => setOpenPanel(openPanel === 'navigation' ? null : 'navigation')}
        >
          <span className="material-symbols-outlined" aria-hidden="true">{openPanel === 'navigation' ? 'close' : 'menu'}</span>
        </button>
        <Link className="site-brand" to="/top" onClick={() => setOpenPanel(null)}>
          <span className="site-brand-symbol material-symbols-outlined" aria-hidden="true">theaters</span>
          <span>{APP_TITLE}</span>
        </Link>
        <nav className="site-navigation" id={navigationId} data-open={openPanel === 'navigation'} aria-label="メインメニュー">
          {menuItems.map(({ key, label, to, href }) => {
            const current = key === activeKey ? 'page' : undefined
            return to ? (
              <Link key={key} to={to} aria-current={current} onClick={() => setOpenPanel(null)}>{label}</Link>
            ) : (
              <a key={key} href={href ?? '#'} aria-current={current} onClick={() => setOpenPanel(null)}>{label}</a>
            )
          })}
        </nav>
        <div className="site-header-tools">
          <button
            type="button"
            ref={searchButton}
            className="theater-icon-button site-search-button"
            aria-label="映画検索を開く"
            aria-controls={searchId}
            aria-expanded={openPanel === 'search'}
            onClick={() => setOpenPanel(openPanel === 'search' ? null : 'search')}
          >
            <span className="material-symbols-outlined" aria-hidden="true">search</span>
          </button>
          <form
            className="site-search"
            id={searchId}
            data-open={openPanel === 'search'}
            role="search"
            onSubmit={(event) => {
              event.preventDefault()
              const search = currentQuery.trim()
              const params = new URLSearchParams(search ? { q: search } : {})
              setOpenPanel(null)
              void navigate({ pathname: '/movies', search: params.toString() })
            }}
          >
            <button type="submit" aria-label="映画を検索する">
              <span className="material-symbols-outlined" aria-hidden="true">search</span>
            </button>
            <input
              type="search"
              ref={searchInput}
              aria-label="映画を検索"
              placeholder="映画を検索"
              value={currentQuery}
              onChange={(event) => (onSearchTextChange ?? setQuery)(event.target.value)}
            />
          </form>
          <Link className="theater-icon-button site-announcements" to="/announcements"
            aria-label={unread ? 'お知らせ（未読' + unread + '件）' : 'お知らせ'}
            aria-current={activeKey === 'announcements' ? 'page' : undefined}
            title="お知らせ" onClick={() => setOpenPanel(null)}>
            <span className="material-symbols-outlined" aria-hidden="true">notifications</span>
            {unread > 0 && <span className="site-announcements-dot" aria-hidden="true" />}
          </Link>
          <button type="button" className="theater-icon-button" aria-label="設定" aria-current={activeKey === 'settings' ? 'page' : undefined} onClick={openSettings}>
            <span className="material-symbols-outlined" aria-hidden="true">settings</span>
          </button>
          <div className="site-account">
            <button
              type="button"
              className="theater-icon-button site-account-button"
              ref={accountButton}
              aria-label={displayName ? `アカウント（${displayName}）` : 'アカウント'}
              aria-expanded={openPanel === 'account'}
              aria-controls={accountId}
              onClick={() => setOpenPanel(openPanel === 'account' ? null : 'account')}
            >
              {user?.thumbnailUrl ? (
                <img src={user.thumbnailUrl} alt="" onError={handleImageError} />
              ) : (
                <span className="material-symbols-outlined" aria-hidden="true">person</span>
              )}
            </button>
            <div className="site-account-menu" id={accountId} hidden={openPanel !== 'account'}>
              <Link to="/user-settings" onClick={() => setOpenPanel(null)}>ユーザー設定</Link>
              <button type="button" onClick={() => { setOpenPanel(null); void onLogout() }}>ログアウト</button>
            </div>
          </div>
        </div>
      </div>
    </header>
  )
}
