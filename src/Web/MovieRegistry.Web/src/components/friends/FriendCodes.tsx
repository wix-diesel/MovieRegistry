import { useState } from 'react'
import { QRCodeSVG } from 'qrcode.react'
import { ApiError } from '../../services/httpClient'
import { addFriend, getFriendCode, regenerateFriendCode } from '../../services/friendService'
import { isFriendCode, scanFriendCode } from './scanFriendCode'
import { useFriendData } from './useFriendData'

export function MyFriendCode() {
  const { data, update, failed, reload } = useFriendData(getFriendCode)
  const [confirming, setConfirming] = useState(false)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')

  const regenerate = async () => {
    setBusy(true)
    try {
      update(await regenerateFriendCode())
      setNotice('新しいコードを発行しました。')
    } catch {
      setNotice('再発行の結果を確認できませんでした。最新のコードを取得します。')
      reload()
    } finally {
      setConfirming(false)
      setBusy(false)
    }
  }

  const copy = async (code: string) => {
    try {
      await navigator.clipboard.writeText(code)
      setNotice('コピーしました。')
    } catch {
      setNotice('コードを選択してコピーしてください。')
    }
  }

  return (
    <section className="theater-panel settings-stack">
      <h2>自分のフレンドコード</h2>
      {failed ? <button className="theater-button" onClick={reload}>コードを再取得</button>
        : !data ? <p>取得中…</p> : (
          <>
            <QRCodeSVG value={data.code} marginSize={4} size={144} role="img" aria-label="自分のフレンド登録用QRコード" />
            <code>{data.code}</code>
            {confirming ? (
              <>
                <p>以前のコードは無効になります。登録済みのフレンドはそのままです。</p>
                <div className="settings-actions">
                  <button className="theater-button" disabled={busy} onClick={() => setConfirming(false)}>キャンセル</button>
                  <button className="theater-button" disabled={busy} onClick={regenerate}>再発行する</button>
                </div>
              </>
            ) : (
              <div className="settings-actions">
                <button className="theater-button" onClick={() => copy(data.code)}>コピー</button>
                <button className="theater-button" onClick={() => setConfirming(true)}>再発行</button>
              </div>
            )}
          </>
        )}
      {notice && <p role="status">{notice}</p>}
    </section>
  )
}

export function RegisterFriend({ onRegistered }: { onRegistered: () => void }) {
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')

  const readQR = async (image: File) => {
    setBusy(true)
    setCode('')
    setNotice('')
    setError('')
    try {
      const value = await scanFriendCode(image)
      if (value) {
        setCode(value)
        setNotice('コードを確認し、「コードを登録」を押してください。')
      } else {
        setError('フレンドコードを読み取れません。12MB以下の画像を選択してください。')
      }
    } catch {
      setError('画像を読み取れません。コードを入力してください。')
    } finally {
      setBusy(false)
    }
  }

  const register = async () => {
    const value = code.trim().toUpperCase()
    setNotice('')
    setError('')
    if (!isFriendCode(value)) {
      setError('16桁のフレンドコードを入力してください。')
      return
    }
    setBusy(true)
    try {
      const { mutual } = await addFriend(value)
      setNotice(mutual ? 'フレンドになりました。' : 'コードを登録しました。相手も登録するとフレンドになります。')
      setCode('')
      onRegistered()
    } catch (e) {
      if (e instanceof ApiError && e.status === 429) {
        setError('登録回数の上限に達しました。時間をおいてお試しください。')
      } else {
        setError('登録できませんでした。相手のコードを確認してください。')
      }
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="theater-panel settings-stack" onSubmit={event => { event.preventDefault(); void register() }}>
      <h2>フレンドを追加</h2>
      <p className="settings-help">お互いのコードを交換し、双方で登録するとフレンドになります。</p>
      <label className="settings-field">
        相手のフレンドコード
        <input value={code} onChange={event => setCode(event.target.value)} disabled={busy} autoComplete="off" spellCheck={false} />
      </label>
      <label className="settings-field">
        QRコードの画像から読み取る
        <input type="file" accept="image/png,image/jpeg,image/webp" disabled={busy} onChange={event => {
          const image = event.target.files?.[0]
          event.target.value = ''
          if (image) void readQR(image)
        }} />
      </label>
      <button type="submit" className="theater-button theater-button-primary" disabled={busy}>コードを登録</button>
      {notice && <p role="status">{notice}</p>}
      {error && <p role="alert" className="settings-error">{error}</p>}
    </form>
  )
}
