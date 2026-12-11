import { useEffect } from 'react'
import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import { buildPageTitle } from '../../config/appConfig'
import { Footer } from '../main/Footer'
import { MainMenuBar } from '../main/MainMenuBar'
import '../../styles/settings-page.css'

interface SettingsLayoutProps {
  title: string
  description?: string
  narrow?: boolean
  activeKey?: string
  breadcrumbRoot?: { label: string; to: string }
  breadcrumbs?: { label: string; to: string }[]
  actions?: ReactNode
  children: ReactNode
}

export function SettingsLayout({ title, description, narrow, activeKey = 'settings', breadcrumbRoot = { label: '設定', to: '/settings' }, breadcrumbs, actions, children }: SettingsLayoutProps) {
  const { logout, accountName } = useAuth()

  useEffect(() => {
    document.title = buildPageTitle(title)
  }, [title])

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar activeKey={activeKey} accountName={accountName} onLogout={logout} />
      <main id="main-content" className={`theater-width settings-main${narrow ? ' settings-main--narrow' : ''}`} tabIndex={-1}>
        {breadcrumbs ? (
          <nav className="settings-breadcrumbs" aria-label="パンくずリスト">
            <Link to={breadcrumbRoot.to}>{breadcrumbRoot.label}</Link>
            {breadcrumbs.map(({ label, to }) => <Link key={to} to={to}>{label}</Link>)}
            <span aria-current="page">{title}</span>
          </nav>
        ) : null}
        <header className="settings-heading">
          <div>
            <h1 className="theater-title">{title}</h1>
            {description ? <p className="settings-help">{description}</p> : null}
          </div>
          {actions ? <div className="settings-actions">{actions}</div> : null}
        </header>
        {children}
      </main>
      <Footer />
    </div>
  )
}
