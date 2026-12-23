import { useEffect, useRef, useState } from 'react'
import { Link, Navigate, useNavigate, useLocation } from 'react-router-dom'
import { useDocumentDraft } from '../auth/documentAccess'
import { ProfileAccessNotice } from '../components/routing/ProfileAccessNotice'
import { safeReturnPath } from '../components/routing/returnPath'
import { useUserProfile } from '../contexts/UserProfileContext'
import type { CurrentUser, UserSettingsInput } from '../models/user'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { ALLOWED_IMAGE_TYPES, IMAGE_ACCEPT, handleImageError } from '../constants/image'
import '../styles/user-settings-page.css'

interface UserSettingsFormProps {
  user: CurrentUser
  returnPath: string
  updateUser: (input: UserSettingsInput) => Promise<void>
  uploadThumbnail: (file: File) => Promise<void>
}

function UserSettingsForm({ user, returnPath, updateUser, uploadThumbnail }: UserSettingsFormProps) {
  const navigate = useNavigate()
  const [userName, setUserName] = useState(user.userName ?? '')
  const [email, setEmail] = useState(user.email ?? '')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [selectedFile, setSelectedFile] = useState<File | null>(null)
  const [previewUrl, setPreviewUrl] = useState<string | null>(null)
  const [uploading, setUploading] = useState(false)
  const [uploadSuccess, setUploadSuccess] = useState(false)
  const fileInputRef = useRef<HTMLInputElement>(null)
  useDocumentDraft(userName !== (user.userName ?? '') || email !== (user.email ?? '') || selectedFile !== null)

  useEffect(() => {
    if (!previewUrl) return
    return () => URL.revokeObjectURL(previewUrl)
  }, [previewUrl])

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setUploadSuccess(false)
    setError(null)
    const file = e.target.files?.[0]
    if (!file) return

    const imageType = ALLOWED_IMAGE_TYPES.find(type => type === file.type)
    if (!imageType) {
      e.target.value = ''
      setSelectedFile(null)
      setPreviewUrl(null)
      setError('JPEG、PNG、BMP、WebP 形式の画像を選択してください。')
      return
    }

    if (file.size > 5 * 1024 * 1024) {
      e.target.value = ''
      setSelectedFile(null)
      setPreviewUrl(null)
      setError('ファイルサイズが上限（5 MB）を超えています。')
      return
    }

    setSelectedFile(file)
    const url = URL.createObjectURL(new Blob([file], { type: imageType }))
    setPreviewUrl(url)
  }

  const handleUpload = async () => {
    if (!selectedFile) return
    setError(null)
    setUploading(true)
    try {
      await uploadThumbnail(selectedFile)
      setUploadSuccess(true)
      setSelectedFile(null)
      setPreviewUrl(null)
      if (fileInputRef.current) fileInputRef.current.value = ''
    } catch (err) {
      setError(err instanceof Error ? err.message : 'アップロード中にエラーが発生しました。')
    } finally {
      setUploading(false)
    }
  }

  const handleSave = async () => {
    setError(null)

    if (!userName.trim()) {
      setError('表示名を入力してください。')
      return
    }
    if (userName.trim().length > 100) {
      setError('表示名は100文字以内で入力してください。')
      return
    }
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
      setError('有効なメールアドレスを入力してください。')
      return
    }

    setSaving(true)
    try {
      await updateUser({ userName: userName.trim(), email: email.trim() })
      navigate(returnPath, { replace: true })
    } catch (err) {
      setError(err instanceof Error ? err.message : '保存中にエラーが発生しました。入力内容を確認してください。')
    } finally {
      setSaving(false)
    }
  }

  const currentThumbnail = previewUrl ?? user.thumbnailUrl
  const busy = saving || uploading

  return (
    <form className="settings-stack" noValidate onSubmit={event => {
      event.preventDefault()
      if (!busy) void handleSave()
    }}>
      <div className="settings-columns user-profile-columns">
        <section className="theater-panel settings-stack" aria-labelledby="profile-account">
          <h2 id="profile-account">アカウント</h2>
          <label className="settings-field">
            システム識別子
            <input value={user.userId} readOnly />
          </label>
          <label className="settings-field">
            表示名
            <input value={userName} onChange={event => setUserName(event.target.value)}
              autoComplete="nickname" maxLength={100} required disabled={busy} />
          </label>
          <label className="settings-field">
            連絡先メール
            <input type="email" value={email} onChange={event => setEmail(event.target.value)}
              autoComplete="email" required disabled={busy} />
          </label>
        </section>

        <section className="theater-panel settings-stack" aria-labelledby="profile-image">
          <h2 id="profile-image">プロフィール画像</h2>
          <div className="user-profile-portrait">
            {currentThumbnail ? (
              <img src={currentThumbnail} alt="プロフィール画像" onError={handleImageError} />
            ) : (
              <span className="material-symbols-outlined" aria-hidden="true">person</span>
            )}
          </div>
          {!currentThumbnail && <p className="settings-help">画像が登録されていません。</p>}
          <label className="settings-field">
            画像ファイル
            <input ref={fileInputRef} type="file" accept={IMAGE_ACCEPT} onChange={handleFileChange} disabled={busy} />
          </label>
          <p className="settings-help">JPEG、PNG、BMP、WebP 形式、5 MB まで</p>
          {selectedFile && (
            <div className="settings-actions">
              <button type="button" className="theater-button" onClick={() => void handleUpload()} disabled={busy}>
                {uploading ? 'アップロード中…' : '画像をアップロード'}
              </button>
            </div>
          )}
          {uploadSuccess && <p className="settings-success" role="status">プロフィール画像を更新しました。</p>}
        </section>
      </div>

      {error && <p className="settings-notice settings-error" role="alert">{error}</p>}
      <div className="settings-actions user-profile-actions">
        <Link className="theater-button" to={returnPath}>キャンセル</Link>
        <button type="submit" className="theater-button theater-button-primary" disabled={busy}>
          {saving ? '保存中…' : '変更を保存'}
        </button>
      </div>
    </form>
  )
}

export default function UserSettingsPage() {
  const { user, status, updateUser, uploadThumbnail } = useUserProfile()
  const location = useLocation()
  const returnPath = safeReturnPath(location.state?.from)

  if (status === 'missing') return <Navigate to="/invite/accept" replace />
  if (status !== 'ready') return <ProfileAccessNotice />

  return (
    <SettingsLayout title="プロフィール設定" narrow breadcrumbs={[]}>
      <UserSettingsForm
        key={user.userId}
        user={user}
        returnPath={returnPath}
        updateUser={updateUser}
        uploadThumbnail={uploadThumbnail}
      />
    </SettingsLayout>
  )
}
