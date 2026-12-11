import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import tmdbMark from '../assets/tmdb-credits.svg'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { getOssLicenses } from '../services/ossLicenseService'
import type { OssLicense } from '../services/ossLicenseService'
import '../styles/oss-licenses-page.css'

type LoadState = { kind: 'loading' } | { kind: 'error' } | { kind: 'loaded'; licenses: OssLicense[] }

export const OssLicensesPage = () => {
  const [state, setState] = useState<LoadState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [expanded, setExpanded] = useState<Set<number>>(new Set())

  useEffect(() => {
    const controller = new AbortController()
    getOssLicenses(controller.signal).then(licenses => {
      if (controller.signal.aborted) return
      setState({ kind: 'loaded', licenses })
      setExpanded(licenses.length > 0 ? new Set([0]) : new Set())
    }).catch(() => {
      if (!controller.signal.aborted) setState({ kind: 'error' })
    })
    return () => controller.abort()
  }, [attempt])

  const licenses = state.kind === 'loaded' ? state.licenses : []
  const allExpanded = licenses.length > 0 && expanded.size === licenses.length

  return (
    <SettingsLayout title="ライセンスとクレジット" description="外部サービスの出典と、利用パッケージの著作権表示・ライセンス本文を確認できます。" breadcrumbs={[]} narrow>
      <section className="theater-panel settings-stack license-credits" aria-labelledby="license-credits-heading">
        <div className="settings-panel-heading"><h2 id="license-credits-heading">外部サービスのクレジット</h2></div>
        <div className="license-tmdb-credit">
          <a className="license-tmdb-mark" href="https://www.themoviedb.org" target="_blank" rel="noopener noreferrer">
            <img src={tmdbMark} alt="TMDB" width={512} height={369} />
          </a>
          <div>
            <p lang="en">This product uses the TMDB API but is not endorsed or certified by TMDB.</p>
            <p>
              ロゴ: Travis Bell。<a href="https://commons.wikimedia.org/wiki/File:Tmdb.new.logo.svg">素材の出典</a>・
              <a href="https://creativecommons.org/licenses/by-sa/4.0/">CC BY-SA 4.0</a>
            </p>
          </div>
        </div>
        <p>
          Wikipedia の「W」アイコンは Wikimedia Foundation の商標で、商標ポリシーに基づいて使用しています。
          Movie Registry は同財団の後援や提携を受けていません。
          <a href="https://foundation.wikimedia.org/wiki/Legal:Wikimedia_trademarks#Wikipedia">素材の出典</a>・
          <a href="https://creativecommons.org/licenses/by-sa/3.0/">CC BY-SA 3.0</a>
        </p>
      </section>
      {state.kind === 'loading' && <p role="status" className="settings-notice">ライセンス情報を読み込んでいます…</p>}
      {state.kind === 'error' && <div role="alert" className="theater-panel settings-stack settings-error">
        <p>ライセンス情報を読み込めませんでした。</p>
        <div className="settings-actions">
          <button className="theater-button" type="button" onClick={() => { setState({ kind: 'loading' }); setAttempt(value => value + 1) }}>再読み込み</button>
        </div>
      </div>}
      {state.kind === 'loaded' && <section className="theater-panel settings-stack" aria-labelledby="oss-packages-heading">
        <div className="settings-panel-heading">
          <h2 id="oss-packages-heading">利用パッケージ <span className="settings-chip">{licenses.length}件</span></h2>
          {licenses.length > 0 && <button className="theater-button" type="button" aria-controls="oss-packages"
            onClick={() => setExpanded(allExpanded ? new Set() : new Set(licenses.map((_, index) => index)))}>
            {allExpanded ? 'すべて折りたたむ' : 'すべて展開'}
          </button>}
        </div>
        {licenses.length === 0 ? <p className="settings-notice">頒布するOSSパッケージはありません。</p> : <div id="oss-packages" className="oss-package-list">
          {licenses.map((license, index) => <details className="oss-package" key={`${license.name}@${license.version}`}
            open={expanded.has(index)} onToggle={event => {
              const open = event.currentTarget.open
              setExpanded(previous => {
                if (previous.has(index) === open) return previous
                const next = new Set(previous)
                if (open) next.add(index)
                else next.delete(index)
                return next
              })
            }}>
            <summary>
              <span className="oss-package-title">{license.name}<span className="oss-version">{license.version}</span></span>
              <span className="settings-chip oss-license-badge">{license.identifier || 'ライセンス情報を参照'}</span>
              <span className="material-symbols-outlined oss-chevron" aria-hidden="true">expand_more</span>
            </summary>
            <div className="oss-package-detail">
              <div className="oss-detail-heading"><h3>著作権表示・ライセンス本文</h3>
                <a className="theater-section-link" href={`https://www.npmjs.com/package/${license.name}/v/${encodeURIComponent(license.version)}`}
                  target="_blank" rel="noopener noreferrer" aria-label="パッケージ情報（新しいタブ）">パッケージ情報<span className="material-symbols-outlined" aria-hidden="true">open_in_new</span></a>
              </div>
              {license.text ? <pre className="oss-license-text" tabIndex={0} role="region" aria-label={`${license.name}のライセンス本文`}>{license.text}</pre>
                : <p className="oss-missing-text">ライセンス本文は配布元のパッケージ情報からご確認ください。</p>}
            </div>
          </details>)}
        </div>}
      </section>}
      <div className="settings-actions">
        <Link className="theater-button" to="/settings">設定に戻る</Link>
      </div>
    </SettingsLayout>
  )
}
