import { isWikipediaLink, type ExternalLink } from '../../utils/externalLinks'
import wikipediaMark from '../../assets/wikipedia-w.svg'
import '../../styles/external-links.css'

interface ExternalLinkListProps {
  links: ExternalLink[]
  layout?: 'icons' | 'rows'
}

// アイコンに表示する短縮記号。未定義のプロバイダーは汎用の記号を返す
const linkIconText = (providerKey: string): string => {
  const marks: Record<string, string> = {
    tmdb: 'TMDB',
    imdb: 'IMDb',
    netflix: 'N',
    amazon: 'PV',
    unext: 'U',
    apple: 'tv+',
    disney: 'D+',
    dmm: 'DMM',
    letterboxd: 'LB',
    wikidata: 'WD',
    wikipedia: 'W',
    allcinema: 'ac',
    allmovie: 'AM',
    rottentomatoes: 'RT',
    metacritic: 'MC',
  }

  return marks[providerKey] ?? '↗'
}

const openExternalLink = (link: ExternalLink) => {
  window.open(link.url, '_blank', 'noopener,noreferrer')
}

// 外部サービスへのリンクを並べて表示する。映画詳細・人物詳細で共通に使用する
export const ExternalLinkList = ({ links, layout = 'icons' }: ExternalLinkListProps) => {
  if (links.length === 0) {
    return null
  }

  if (layout === 'rows') {
    return (
      <ul className="external-link-rows">
        {links.map((link) => (
          <li key={`${link.providerKey}-${link.url}`}>
            <a className="theater-button" href={link.url} target="_blank" rel="noopener noreferrer">
              {isWikipediaLink(link) ? (
                <span className="external-wikipedia-mark" aria-hidden="true">
                  <img src={wikipediaMark} alt="" width={28} height={28} />
                  <sup>™</sup>
                </span>
              ) : null}
              {link.providerLabel}
              <span className="material-symbols-outlined" aria-hidden="true">open_in_new</span>
            </a>
          </li>
        ))}
      </ul>
    )
  }

  return (
    <div className="external-link-actions">
      {links.map((link) => (
        <button
          key={`${link.providerKey}-${link.url}`}
          type="button"
          className={`external-link-icon ${link.providerKey}`}
          onClick={() => openExternalLink(link)}
          aria-label={`${link.providerLabel} を別タブで開く`}
          title={`${link.providerLabel} を開く`}
        >
          <span className="icon-mark">{linkIconText(link.providerKey)}</span>
          <span className="icon-label">{link.providerLabel}</span>
        </button>
      ))}
    </div>
  )
}
