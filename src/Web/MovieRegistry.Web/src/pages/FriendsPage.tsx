import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useUserProfile } from '../contexts/UserProfileContext'
import { MyFriendCode, RegisterFriend } from '../components/friends/FriendCodes'
import { FriendList } from '../components/friends/FriendList'
import { SharingSettings } from '../components/friends/SharingSettings'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { friendsEnabled } from '../config/friends'

export default function FriendsPage() {
  const [revision, setRevision] = useState(0)
  const { user } = useUserProfile()
  const name = user?.userName?.trim()
  if (!friendsEnabled) return null
  return (
    <SettingsLayout title="フレンドと共有" breadcrumbs={[]} narrow>
      <p className="settings-help">
        相互登録すると、所有映画の共有がオフでも相手の一覧に表示名が載ります。
        {user && <>現在の表示名は「{name && !name.includes('@') ? name : 'フレンド'}」です。</>}
        <Link to="/user-settings">表示名を確認・変更する</Link>
      </p>
      <FriendList key={revision} />
      <SharingSettings />
      <div className="settings-columns">
        <MyFriendCode />
        <RegisterFriend onRegistered={() => {
          setRevision(index => index + 1)
          window.dispatchEvent(new Event('friends-changed'))
        }} />
      </div>
    </SettingsLayout>
  )
}
