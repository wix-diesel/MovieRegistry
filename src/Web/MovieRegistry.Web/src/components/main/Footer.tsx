import { Link } from 'react-router-dom'
import { APP_TITLE } from '../../config/appConfig'

export const Footer = () => (
  <footer className="site-footer">
    <div className="theater-width site-footer-inner">
      <Link className="site-brand" to="/top">{APP_TITLE}</Link>
    </div>
  </footer>
)
