import { Link } from 'react-router-dom'
import { APP_TITLE } from '../../config/appConfig'

interface MainNavigationProps {
  accountName: string | null
  onLogout: () => Promise<void>
}

export const MainNavigation = ({
  accountName,
  onLogout,
}: MainNavigationProps) => (
  <header className="main-header">
    <div>
      <p className="eyebrow">{APP_TITLE}</p>
      <h1 className="main-title">Top Page</h1>
    </div>
    <nav className="main-nav">
      <Link to="/main">Home</Link>
      <Link to="/login">Login</Link>
      <button type="button" className="btn ghost" onClick={() => void onLogout()}>
        Sign out
      </button>
    </nav>
    <p className="account-name">{accountName ?? 'Signed in'}</p>
  </header>
)
