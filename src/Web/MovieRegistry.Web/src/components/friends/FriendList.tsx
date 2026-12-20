import { useState } from 'react'
import { listFriends, removeFriend, type Friend } from '../../services/friendService'
import { SharedMovieList } from './SharedMovieList'
import { useFriendData } from './useFriendData'

export function FriendList() {
  const { data, update, failed, reload } = useFriendData(listFriends)
  const [selected, setSelected] = useState<Friend>()
  const [removing, setRemoving] = useState<Friend>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const remove = async (friend: Friend) => {
    setBusy(true)
    setError('')
    try {
      await removeFriend(friend.userId)
      update(current => current?.filter(item => item.userId !== friend.userId))
      if (selected?.userId === friend.userId) setSelected(undefined)
      setRemoving(undefined)
      window.dispatchEvent(new Event('friends-changed'))
    } catch {
      setError('解除を確認できませんでした。最新の一覧を確認してください。')
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <section className="theater-panel settings-stack">
        <div className="settings-panel-heading">
          <h2>フレンド一覧</h2>
          <button className="theater-button" disabled={busy} onClick={() => {
            setSelected(undefined)
            setRemoving(undefined)
            setError('')
            reload()
          }}>一覧を更新</button>
        </div>
        {failed ? <p role="alert">一覧を取得できませんでした。</p>
          : !data ? <p>読み込み中…</p>
          : data.length === 0 ? <p className="settings-help">お互いに登録したフレンドがここに表示されます。</p>
          : data.map(friend => (
            <div className="settings-panel-heading" key={friend.userId}>
              <strong>{friend.displayName}</strong>
              <div className="settings-actions">
                <button
                  className="theater-button"
                  aria-pressed={selected?.userId === friend.userId}
                  onClick={() => setSelected(selected?.userId === friend.userId ? undefined : friend)}
                >共有映画</button>
                <button className="theater-button" disabled={busy} onClick={() => {
                  setError('')
                  setRemoving(friend)
                }}>解除</button>
              </div>
            </div>
          ))}
        {removing && (
          <div className="settings-notice settings-stack">
            <p>{removing.displayName} さんとのフレンド登録を解除しますか？ お互いの所有映画が見えなくなり、再登録には双方の操作が必要です。</p>
            <div className="settings-actions">
              <button className="theater-button" disabled={busy} onClick={() => setRemoving(undefined)}>キャンセル</button>
              <button className="theater-button settings-error" disabled={busy} onClick={() => remove(removing)}>解除する</button>
            </div>
            {error && <p role="alert" className="settings-error">{error}</p>}
          </div>
        )}
      </section>
      {selected && <SharedMovieList key={selected.userId} friend={selected} />}
    </>
  )
}
