import { useState } from 'react'
import { Link } from 'react-router-dom'
import { getSharing, setSharing } from '../../services/friendService'
import { useFriendData } from './useFriendData'

export function SharingSettings() {
  const { data, update, failed, reload } = useFriendData(getSharing)
  const [confirming, setConfirming] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const save = async (enabled: boolean) => {
    setBusy(true)
    setError('')
    try {
      update(await setSharing(enabled))
      setConfirming(false)
    } catch {
      setError('設定の変更を確認できませんでした。画面を再読み込みしてご確認ください。')
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="theater-panel settings-stack">
      <div className="settings-panel-heading">
        <h2>所有映画の共有</h2>
        {data && <span className="settings-chip">{data.enabled ? '共有中' : '非公開'}</span>}
      </div>
      <p>現在と今後の相互フレンド全員に、表示名と今までに所有登録した映画、今後登録する映画を共有します。</p>
      <p className="settings-help">共有したくない映画は映画詳細から除外できます。メモ・評価・ほしいリストは共有されません。</p>
      {failed ? <button className="theater-button" onClick={reload}>共有設定を再取得</button>
        : !data ? <p>設定を取得中…</p>
        : data.enabled ? (
          <div className="settings-actions">
            <button className="theater-button" disabled={busy} onClick={() => save(false)}>共有を停止</button>
          </div>
        ) : (
          <>
            <p className="settings-help">以前のメモ保存で所有済みになった作品が含まれている場合があります。共有前に一覧を確認してください。</p>
            <div className="settings-actions">
              <Link className="theater-button" to="/owned">所有映画を確認</Link>
              {confirming ? (
                <>
                  <button className="theater-button" disabled={busy} onClick={() => setConfirming(false)}>キャンセル</button>
                  <button className="theater-button theater-button-primary" disabled={busy} onClick={() => save(true)}>同意して共有する</button>
                </>
              ) : <button className="theater-button" onClick={() => setConfirming(true)}>共有を開始</button>}
            </div>
          </>
        )}
      {error && <p className="settings-error" role="alert">{error}</p>}
    </section>
  )
}
