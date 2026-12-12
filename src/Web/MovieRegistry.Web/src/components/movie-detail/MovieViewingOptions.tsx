import { useEffect, useMemo, useState } from 'react'
import type { MovieWatchProviderGroup } from '../../models/movie'
import type { BroadcastAudio, BroadcastBand, MovieBroadcast, MovieBroadcastInput, MovieBroadcastList } from '../../models/movieBroadcast'
import { createMovieBroadcast, getMovieBroadcasts } from '../../services/movieBroadcastService'
import { broadcastDate, broadcastDay, broadcastEnd, broadcastTime, safeProgramUrl } from '../../utils/broadcast'
import { WatchProviderList } from '../main/WatchProviderList'
import { BroadcastEditorDialog } from './BroadcastEditorDialog'
import '../../styles/movie-viewing-options.css'

interface Props {
  movieId: number
  groups: MovieWatchProviderGroup[]
  watchPageUrl: string | null
  providersFailed?: boolean
  canEdit: boolean
}

const audioLabels: Record<BroadcastAudio, string> = { Unknown: '未確認', Subtitled: '字幕', Dubbed: '吹替', Original: '原語' }
const Icon = ({ name }: { name: string }) => <span className="material-symbols-outlined" aria-hidden="true">{name}</span>

const BroadcastRow = ({ item }: { item: MovieBroadcast }) => {
  const url = safeProgramUrl(item.programUrl)

  return (
    <article className="broadcast-row" aria-label={`${broadcastDay(item.startsAt)} ${item.channelName}`}>
      <span className="broadcast-date">{broadcastDay(item.startsAt)}</span>
      <span className="broadcast-time">
        <time dateTime={item.startsAt}>{broadcastTime(item.startsAt)}</time>
        <span aria-hidden="true">–</span>
        <time dateTime={item.endsAt}>{broadcastEnd(item)}</time>
      </span>
      <span className="broadcast-station">
        <span className="band">{item.band}</span>
        {url ? (
          <a
            className="broadcast-station-name"
            href={url}
            target="_blank"
            rel="noopener noreferrer"
            aria-label={`${item.channelName}の番組ページ`}
          >
            {item.channelName}
          </a>
        ) : <span className="broadcast-station-name">{item.channelName}</span>}
        {item.channelNumber ? <span>{item.channelNumber}</span> : null}
      </span>
      <span className="broadcast-badges">
        {item.audio !== 'Unknown' ? <span className="tag">{audioLabels[item.audio]}</span> : null}
        {item.isFree !== null ? <span className="tag">{item.isFree ? '無料' : '有料'}</span> : null}
        {item.quality ? <span className="tag">{item.quality}</span> : null}
      </span>
    </article>
  )
}

export const MovieViewingOptions = ({ movieId, groups, watchPageUrl, providersFailed = false, canEdit }: Props) => {
  const [data, setData] = useState<MovieBroadcastList | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [version, setVersion] = useState(0)
  const [band, setBand] = useState<BroadcastBand | 'all'>('all')
  const [audio, setAudio] = useState<BroadcastAudio | 'all'>('all')
  const [editorOpen, setEditorOpen] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    let active = true
    getMovieBroadcasts(movieId).then(result => {
      if (active) { setData(result); setNow(Date.now()) }
    }).catch(() => {
      if (active) setError('放送予定の取得に失敗しました。')
    }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [movieId, version])

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 60_000)
    return () => window.clearInterval(timer)
  }, [])

  const schedules = useMemo(() => (data?.items ?? [])
    .filter(item => Date.parse(item.endsAt) > now)
    .sort((a, b) => Date.parse(a.startsAt) - Date.parse(b.startsAt) || a.id - b.id), [data, now])
  const visible = schedules.filter(item => (band === 'all' || item.band === band) && (audio === 'all' || item.audio === audio))
  const reset = () => {
    setBand('all')
    setAudio('all')
  }
  const reload = () => {
    setLoading(true)
    setError(null)
    setVersion(value => value + 1)
  }

  const save = async (input: MovieBroadcastInput) => {
    await createMovieBroadcast(movieId, input)
    setEditorOpen(false)
    setNotice('放送予定を保存しました。')
    reload()
  }

  return (
    <section className="theater-panel movie-viewing-options" id="watch-options" aria-labelledby="movie-viewing-title">
      <div className="heading-row">
        <h2 id="movie-viewing-title">視聴方法</h2>
        <span className="region"><Icon name="public" />日本</span>
      </div>
      {notice ? <p className="viewing-feedback" role="status">{notice}</p> : null}
      <div className="watch-grid">
        <div className="streaming">
          {groups.length > 0 ? (
            <WatchProviderList groups={groups} watchPageUrl={watchPageUrl} heading="配信サービス" />
          ) : (
            <p className="viewing-empty">
              {providersFailed ? '配信情報を取得できませんでした。' : '配信情報はありません。'}
            </p>
          )}
        </div>
        <section className="schedule-block" aria-label="BS・CS 放送予定">
          <div className="schedule-head">
            <div className="schedule-title">
              <Icon name="tv" />
              <h3>BS・CS 放送予定</h3>
              {!loading && !error ? <span className="total">{visible.length}件</span> : null}
            </div>
            {canEdit ? (
              <button type="button" className="theater-button broadcast-register" onClick={() => setEditorOpen(true)}>
                <Icon name="add" />放送予定を登録
              </button>
            ) : null}
          </div>
          {loading ? <p className="viewing-empty" role="status">放送予定を読み込み中...</p> : null}
          {error && !loading ? (
            <div className="viewing-error" role="alert">
              <p>{error}</p>
              <button type="button" className="theater-button" onClick={reload}>再読み込み</button>
            </div>
          ) : null}
          {!loading && !error ? (
            <>
              {data ? <p className="range">{broadcastDate(data.from)} – {broadcastDate(data.until)}（現地時間）</p> : null}
              <div className="filters">
                <div className="filter-tabs" role="group" aria-label="放送種別">
                  {(['all', 'BS', 'CS'] as const).map(value => (
                    <button
                      type="button"
                      className="filter-tab"
                      key={value}
                      aria-pressed={band === value}
                      onClick={() => setBand(value)}
                    >
                      {value === 'all' ? 'すべて' : value}
                      <small>{schedules.filter(item => value === 'all' || item.band === value).length}</small>
                    </button>
                  ))}
                </div>
                <select
                  className="language-filter"
                  aria-label="音声の種類"
                  value={audio}
                  onChange={event => setAudio(event.target.value as BroadcastAudio | 'all')}
                >
                  <option value="all">字幕・吹替すべて</option>
                  <option value="Subtitled">字幕</option>
                  <option value="Dubbed">吹替</option>
                  <option value="Original">原語</option>
                  <option value="Unknown">未確認</option>
                </select>
              </div>
              <div className="schedule-list" role="region" aria-label="放送日時・チャンネル一覧">
                {visible.length > 0 ? visible.map(item => <BroadcastRow key={item.id} item={item} />) : (
                  <div className="empty">
                    <p>{schedules.length === 0 ? '今後30日間の放送予定は登録されていません。' : '条件に一致する放送予定はありません。'}</p>
                    {schedules.length > 0 ? <button type="button" className="theater-button" onClick={reset}>条件をリセット</button> : null}
                  </div>
                )}
              </div>
              {data ? (
                <div className="broadcast-footer">
                  <span>取得日時：{broadcastDate(data.from)} {broadcastTime(data.from)}</span>
                  <span>開始日時順</span>
                </div>
              ) : null}
            </>
          ) : null}
          <p className="disclaimer"><Icon name="info" /><span>放送予定は変更される場合があります。最新情報は各局の番組ページでご確認ください。</span></p>
        </section>
      </div>
      {editorOpen ? <BroadcastEditorDialog value={null} onClose={() => setEditorOpen(false)} onSave={save} /> : null}
    </section>
  )
}
