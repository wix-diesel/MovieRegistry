import { useState } from 'react'
import type { MovieWatchProvider, MovieWatchProviderGroup } from '../../models/movie'
import '../../styles/watch-providers.css'

interface WatchProviderListProps {
  // API がグループ化・整列済みで返す配信情報。受け取った順のまま描画する
  groups: MovieWatchProviderGroup[]
  // TMDB の視聴ページ URL。null なら遷移操作を表示しない
  watchPageUrl: string | null
  heading?: string
}

interface WatchProviderLogoProps {
  provider: MovieWatchProvider
}

// ロゴが未取得・読み込み失敗のいずれでもサービス名称のみの表示へ落とす
const WatchProviderLogo = ({ provider }: WatchProviderLogoProps) => {
  const [hasLogoError, setHasLogoError] = useState(false)

  if (provider.logoUrl === null || hasLogoError) {
    return null
  }

  return (
    <img
      className="watch-provider-logo"
      src={provider.logoUrl}
      alt=""
      loading="lazy"
      onError={() => setHasLogoError(true)}
    />
  )
}

// 映画詳細に配信サービスを提供形態ごとに表示する。TMDB の利用条件により出典表示を常に含む
export const WatchProviderList = ({ groups, watchPageUrl, heading = '視聴できるサービス' }: WatchProviderListProps) => {
  if (groups.length === 0) {
    return null
  }

  return (
    <section className="watch-providers" aria-label="配信サービス">
      <div className="watch-provider-header">
        <h2><span className="material-symbols-outlined" aria-hidden="true">smart_display</span>{heading}</h2>
      </div>

      <div className="watch-provider-groups">
        {groups.map((group) => (
          <div key={group.offerType} className={`watch-provider-group ${group.offerType}`}>
            <h3 className="watch-provider-group-label">{group.offerType === 'flatrate' ? '見放題' : group.label}</h3>

            <ul className="watch-provider-items">
              {group.providers.map((provider) => {
                const content = <><WatchProviderLogo provider={provider} /><span className="watch-provider-name" title={provider.name}>{provider.name}</span></>
                return <li key={`${group.offerType}-${provider.providerId}`} className="watch-provider-item">
                  {watchPageUrl !== null ? (
                    <a className="watch-provider-service" href={watchPageUrl} target="_blank" rel="noopener noreferrer" aria-label={`${provider.name}の配信情報（TMDB）`}>
                      {content}<span className="material-symbols-outlined" aria-hidden="true">open_in_new</span>
                    </a>
                  ) : <div className="watch-provider-service">{content}</div>}
                </li>
              })}
            </ul>
          </div>
        ))}
      </div>

      <div className="watch-provider-footer">
        <p className="watch-provider-attribution">情報提供: TMDB / JustWatch</p>
        {watchPageUrl !== null ? (
          <a
            className="watch-provider-page-link"
            href={watchPageUrl}
            target="_blank"
            rel="noopener noreferrer"
          >
            視聴ページを開く
            <span className="material-symbols-outlined" aria-hidden="true">open_in_new</span>
          </a>
        ) : null}
      </div>
    </section>
  )
}

