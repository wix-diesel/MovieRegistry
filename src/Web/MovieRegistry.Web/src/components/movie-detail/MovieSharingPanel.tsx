import { useEffect, useState } from 'react'
import {
  getFriendOwners,
  getMovieSharing,
  setMovieExcluded,
  type FriendOwner,
  type MovieSharing,
} from '../../services/movieSharingService'

export const FriendOwners = ({ movieId }: { movieId: number }) => {
  const [owners, setOwners] = useState<FriendOwner[]>([])

  useEffect(() => {
    let request: AbortController
    const refresh = () => {
      request?.abort()
      request = new AbortController()
      const { signal } = request
      void getFriendOwners(movieId, signal).then(
        result => { if (!signal.aborted) setOwners(result) },
        () => { if (!signal.aborted) setOwners([]) },
      )
    }
    const invalidate = () => {
      setOwners([])
      refresh()
    }
    refresh()
    window.addEventListener('friends-changed', invalidate)
    return () => {
      request.abort()
      window.removeEventListener('friends-changed', invalidate)
    }
  }, [movieId])

  if (!owners.length) return null
  return (
    <section className="movie-friend-owners" aria-labelledby="friend-owners-title">
      <h2 id="friend-owners-title">
        <span className="material-symbols-outlined" aria-hidden="true">group</span>
        所有しているフレンド
      </h2>
      <ul>
        {owners.map(({ displayName }, index) => <li key={index}>{displayName}</li>)}
      </ul>
    </section>
  )
}

export const MovieSharingPanel = ({ movieId, owned }: { movieId: number; owned: boolean }) => {
  const [sharing, setSharing] = useState<MovieSharing | null>(null)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    void getMovieSharing(movieId, controller.signal).then(
      result => { if (!controller.signal.aborted) setSharing(result) },
      () => { if (!controller.signal.aborted) setError('この映画の共有設定を確認できませんでした。') },
    )
    return () => controller.abort()
  }, [movieId])

  const changeExcluded = async (excluded: boolean) => {
    setSaving(true)
    setError('')
    try {
      setSharing(await setMovieExcluded(movieId, excluded))
    } catch {
      setError('共有設定の変更に失敗しました。再読み込みして確認してください。')
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="movie-detail-help">
      {sharing && (
        <>
          <label className="movie-sharing-choice">
            <input type="checkbox" checked={sharing.excluded} disabled={saving}
              onChange={event => void changeExcluded(event.target.checked)} />
            この映画をフレンドに公開しない
          </label>
          <span aria-live="polite">
            {saving ? '更新中…' : error ? '' : !sharing.enabled ? 'フレンド共有はオフです。'
              : sharing.excluded ? 'この映画は非公開です。'
              : owned ? '所有情報を相互フレンドに公開中です。' : '所有登録すると相互フレンドに公開されます。'}
          </span>
        </>
      )}
      {error && <p className="movie-detail-error-text" role="alert">{error}</p>}
    </div>
  )
}
