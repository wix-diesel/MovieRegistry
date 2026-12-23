import type { NavigateOptions } from 'react-router-dom'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { ADMIN_ROLES, WRITER_ROLES, hasAnyRole } from '../auth/roles'
import { friendsEnabled } from '../config/friends'
import { UserInvitationPanel } from '../components/usermanagement/UserInvitationPanel'
import { SettingsCard } from '../components/settings/SettingsCard'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { settingsDocumentPaths } from '../components/routing/returnPath'
import { documentKindLabels } from '../models/document'

const documentCards = [
  { kind: 'Terms', icon: 'gavel' },
  { kind: 'Privacy', icon: 'privacy_tip' },
] as const

interface NavigationCard {
  icon: string
  title: string
  description: string
  path: string
  navigateOptions?: NavigateOptions
  enabled?: boolean
  requiredRoles?: readonly string[]
}

const SETTINGS_GROUPS: readonly { title: string; cards: readonly NavigationCard[] }[] = [
  {
    title: 'アカウント',
    cards: [{
      icon: 'person',
      title: 'プロフィール設定',
      description: '表示名・メールアドレス・画像を編集',
      path: '/user-settings',
      navigateOptions: { state: { from: '/settings' } },
    }, {
      icon: 'group',
      title: 'フレンドと共有',
      description: 'フレンドを登録して所有映画を共有',
      path: '/settings/friends',
      enabled: friendsEnabled,
    }],
  },
  {
    title: '作品の登録・管理',
    cards: [
      {
        icon: 'add_to_photos',
        title: '映画一括登録',
        description: 'TMDB IDやファイルから作品情報を取り込む',
        path: '/settings/movie-registration',
        requiredRoles: WRITER_ROLES,
      },
      {
        icon: 'video_library',
        title: 'シリーズ登録',
        description: '収録作品と順番を指定して作成',
        path: '/series/new',
        requiredRoles: WRITER_ROLES,
      },
      {
        icon: 'person_add',
        title: '人物登録',
        description: 'プロフィールと人物画像を新規登録',
        path: '/persons/new',
        requiredRoles: WRITER_ROLES,
      },
      {
        icon: 'sell',
        title: 'タグ管理',
        description: '映画タグ・人物タグを登録、編集、削除',
        path: '/settings/tags',
        requiredRoles: WRITER_ROLES,
      },
      {
        icon: 'live_tv',
        title: 'BS・CS放送管理',
        description: '手動登録・JSON・CSV一括登録・登録履歴',
        path: '/settings/movie-broadcasts',
        requiredRoles: WRITER_ROLES,
      },
    ],
  },
  {
    title: 'アプリの管理',
    cards: [
      {
        icon: 'group',
        title: 'ユーザー管理',
        description: '招待、権限、利用状態を管理',
        path: '/settings/user-management',
        requiredRoles: ADMIN_ROLES,
      },
      {
        icon: 'description',
        title: 'ライセンスとクレジット',
        description: 'OSSライセンスと外部サービスの出典を確認',
        path: '/settings/oss-licenses',
      },
    ],
  },
]

export default function SettingsPage() {
  const { roles } = useAuth()
  const navigate = useNavigate()

  return (
    <SettingsLayout title="設定">
      {SETTINGS_GROUPS.map(({ title, cards }) => {
        const visibleCards = cards.filter(card => card.enabled !== false && (!card.requiredRoles || hasAnyRole(roles, card.requiredRoles)))
        if (visibleCards.length === 0) return null

        return (
          <section key={title} className="theater-panel settings-stack">
            <h2>{title}</h2>
            <div className="settings-grid">
              {visibleCards.map(({ path, navigateOptions, icon, title, description }) => (
                <SettingsCard
                  key={path}
                  icon={icon}
                  title={title}
                  description={description}
                  onActivate={() => navigateOptions ? navigate(path, navigateOptions) : navigate(path)}
                />
              ))}
            </div>
          </section>
        )
      })}
      <UserInvitationPanel />
      <section id="settings-documents" className="theater-panel settings-stack" aria-labelledby="settings-documents-title">
        <h2 id="settings-documents-title">規約とプライバシー</h2>
        <div className="settings-grid">
          {documentCards.map(({ kind, icon }) => (
            <Link key={kind} className="settings-card" to={settingsDocumentPaths[kind]} state={{ from: '/settings' }}>
              <span className="material-symbols-outlined" aria-hidden="true">{icon}</span>
              <strong>{documentKindLabels[kind]}</strong>
            </Link>
          ))}
        </div>
      </section>
    </SettingsLayout>
  )
}
