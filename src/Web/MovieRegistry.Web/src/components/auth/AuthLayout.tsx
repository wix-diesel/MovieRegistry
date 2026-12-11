import type { ReactNode } from 'react'
import theaterImage from '../../assets/account-theater.jpg'
import { APP_TITLE } from '../../config/appConfig'
import '../../styles/site-header.css'
import '../../styles/auth-page.css'

export function AuthLayout({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <header className="site-header">
        <div className="theater-width site-header-inner">
          <span className="site-brand">
            <span className="site-brand-symbol material-symbols-outlined" aria-hidden="true">theaters</span>
            {APP_TITLE}
          </span>
        </div>
      </header>
      <main id="main-content" className="theater-width auth-page" tabIndex={-1}>
        <section className="theater-panel auth-panel" aria-labelledby="auth-title">
          <div className="auth-art">
            <img src={theaterImage} alt="" decoding="async" />
          </div>
          <div className="auth-content">
            <h1 id="auth-title" className="theater-title">{title}</h1>
            {children}
          </div>
        </section>
      </main>
    </div>
  )
}
