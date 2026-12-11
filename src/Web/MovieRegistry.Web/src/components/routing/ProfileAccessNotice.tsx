import { useState } from 'react'
import { useAuth } from '../../auth/AuthProvider'
import { useUserProfile } from '../../contexts/UserProfileContext'

export const ForbiddenPanel = () => (
  <div className="route-forbidden" role="alert">
    <h1>アクセス権限がありません</h1>
    <p>このページを表示するために必要な権限が割り当てられていません。</p>
  </div>
)

export const ProfileAccessNotice = () => {
  const { logout } = useAuth()
  const { status, refetch } = useUserProfile()
  const [retrying, setRetrying] = useState(false)

  const retry = async () => {
    setRetrying(true)
    try {
      await refetch()
    } finally {
      setRetrying(false)
    }
  }

  return (
    <section className="route-forbidden">
      {status === 'loading' && <p role="status">プロフィールを確認しています...</p>}
      {status === 'forbidden' && <ForbiddenPanel />}
      {status !== 'loading' && status !== 'forbidden' && (
        <div role="alert">
          <h1>{status === 'unavailable' ? 'ユーザーサービスを一時的に利用できません' : 'プロフィールを確認できません'}</h1>
          <p>時間をおいて再試行してください。</p>
          <button type="button" disabled={retrying} onClick={() => void retry()}>再試行</button>
        </div>
      )}
      <button type="button" onClick={() => void logout()}>ログアウト</button>
    </section>
  )
}
