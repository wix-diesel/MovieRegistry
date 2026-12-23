import { CatalogEditorHeader } from '../components/catalog-edit/CatalogEditorHeader'
import { ProcessingImage } from '../components/common/ProcessingImage'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useBlocker, useNavigate, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { useDocumentDraft } from '../auth/documentAccess'
import { Footer } from '../components/main/Footer'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { MAX_TAG_SUGGESTIONS, TagField, type TagChip } from '../components/common/TagField'
import { buildPageTitle } from '../config/appConfig'
import type { PersonDetail, PersonImage, PersonTagRef } from '../models/personDetail'
import type { TagItem } from '../models/tag'
import {
  createPerson,
  deletePerson,
  getPersonDetail,
  registerExternalImage,
  updatePerson,
  uploadPersonImage,
} from '../services/personService'
import { fetchTags } from '../services/tagService'
import { handleImageError, IMAGE_ACCEPT, validateImageFile } from '../constants/image'
import '../styles/collection.css'
import '../styles/catalog-editor.css'

interface PersonEditPageProps {
  mode?: 'create' | 'edit'
}

const FRONTEND_GENDER_OPTIONS = [
  { label: 'Male', backendValue: 'Man' },
  { label: 'Female', backendValue: 'Woman' },
  { label: 'Other', backendValue: 'Unknown' },
] as const

const backendToFrontendGender = (backendValue: string | null): string => {
  if (backendValue === 'Man') return 'Male'
  if (backendValue === 'Woman') return 'Female'
  return 'Other'
}

// ローカルで管理するアップロード前ファイルの型
type UploadStatus = 'pending' | 'uploading' | 'error'

interface PendingImage {
  id: string
  file: File
  previewUrl: string
  status: UploadStatus
  errorMessage: string | null
}

interface PendingExternalUrl {
  id: string
  url: string
  status: UploadStatus
  errorMessage: string | null
}

// 失敗した画像は「再試行」を押すまで再送されないため、必要な操作を明示する
const IMAGE_RETRY_HINT = '失敗した画像の「再試行」を押してから、再度保存してください。'

export const PersonEditPage = ({ mode = 'edit' }: PersonEditPageProps) => {
  const { id } = useParams()
  const { accountName, logout } = useAuth()
  const navigate = useNavigate()
  const [searchText, setSearchText] = useState('')

  const isCreateMode = mode === 'create'

  const [person, setPerson] = useState<PersonDetail | null>(null)
  const [isLoading, setIsLoading] = useState(!isCreateMode)
  const [loadError, setLoadError] = useState<string | null>(null)
  // 作成モードで登録済みの人物 ID。再保存時の二重登録を防ぐ
  const [createdPersonId, setCreatedPersonId] = useState<number | null>(null)

  const [name, setName] = useState('')
  const [englishName, setEnglishName] = useState('')
  const [birthday, setBirthday] = useState('')
  const [gender, setGender] = useState('Other')
  const [biography, setBiography] = useState('')

  const [nameError, setNameError] = useState<string | null>(null)
  const [saveError, setSaveError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)

  // タグ付与（候補は人物タグのみ。映画編集ページと同一の操作感）
  const [tagItems, setTagItems] = useState<PersonTagRef[]>([])
  const [tagInput, setTagInput] = useState('')
  const [tagOptions, setTagOptions] = useState<TagItem[]>([])
  const [tagOptionsError, setTagOptionsError] = useState<string | null>(null)

  // 人物削除
  const [isDeleting, setIsDeleting] = useState(false)
  const [deleteError, setDeleteError] = useState<string | null>(null)
  // 削除成功時にナビゲーションガードを通過させるためのフラグ
  const bypassGuardRef = useRef(false)

  // 画像管理 state
  const [pendingImages, setPendingImages] = useState<PendingImage[]>([])
  const [deletedImageIds, setDeletedImageIds] = useState<Set<number>>(new Set())
  const [pendingExternalUrls, setPendingExternalUrls] = useState<PendingExternalUrl[]>([])
  const [externalUrlInput, setExternalUrlInput] = useState('')
  const [externalUrlInputError, setExternalUrlInputError] = useState<string | null>(null)


  const hasUnsavedImages =
    pendingImages.length > 0 || pendingExternalUrls.length > 0 || deletedImageIds.size > 0
  const savedTagIds = new Set(person?.tags.map(tag => tag.id))
  const hasDraft = hasUnsavedImages || Boolean(tagInput || externalUrlInput) ||
    name !== (person?.name ?? '') || englishName !== (person?.englishName ?? '') ||
    birthday !== (person?.birthday ?? '') || gender !== backendToFrontendGender(person?.gender ?? null) ||
    biography !== (person?.biography ?? '') ||
    tagItems.length !== savedTagIds.size || tagItems.some(tag => !savedTagIds.has(tag.id))

  useDocumentDraft(hasDraft)

  // ブラウザバック・リロード時の未保存ガード
  useEffect(() => {
    if (!hasUnsavedImages) return

    const handler = (e: BeforeUnloadEvent) => {
      e.preventDefault()
      e.returnValue = ''
    }
    window.addEventListener('beforeunload', handler)
    return () => window.removeEventListener('beforeunload', handler)
  }, [hasUnsavedImages])

  // React Router のナビゲーションガード
  const blocker = useBlocker(() => hasUnsavedImages && !bypassGuardRef.current)

  useEffect(() => {
    if (blocker.state === 'blocked') {
      const confirmed = window.confirm('未保存の画像があります。ページを離れますか？')
      if (confirmed) {
        blocker.proceed()
      } else {
        blocker.reset()
      }
    }
  }, [blocker])

  const personId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  // タグ候補の取得に失敗した場合はタグ欄のみエラー状態にし、他項目の編集・保存は妨げない
  const loadTagOptions = useCallback(async () => {
    try {
      setTagOptions(await fetchTags('Person'))
      setTagOptionsError(null)
    } catch {
      setTagOptions([])
      setTagOptionsError('タグ候補の取得に失敗しました。')
    }
  }, [])

  const loadData = useCallback(async () => {
    if (isCreateMode) {
      setIsLoading(false)
      await loadTagOptions()
      return
    }

    if (personId === null) {
      setLoadError('人物 ID が不正です。')
      setIsLoading(false)
      return
    }

    setLoadError(null)
    setIsLoading(true)

    try {
      const detail = await getPersonDetail(personId)
      setPerson(detail)
      setName(detail.name)
      setEnglishName(detail.englishName ?? '')
      setBirthday(detail.birthday ?? '')
      setGender(backendToFrontendGender(detail.gender))
      setBiography(detail.biography)
      setTagItems(detail.tags)
      await loadTagOptions()
    } catch (error) {
      setLoadError(
        error instanceof Error ? error.message : '人物情報の取得に失敗しました。',
      )
    } finally {
      setIsLoading(false)
    }
  }, [isCreateMode, personId, loadTagOptions])

  useEffect(() => {
    const timerId = window.setTimeout(() => {
      void loadData()
    }, 0)
    return () => window.clearTimeout(timerId)
  }, [loadData])

  useEffect(() => {
    document.title = buildPageTitle(isCreateMode ? '人物を登録' : '人物を編集')
  }, [isCreateMode])

  // ファイル選択ハンドラ（複数選択対応）
  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = e.target.files
    if (!files || files.length === 0) return

    const newPending: PendingImage[] = []
    for (const file of Array.from(files)) {
      const previewUrl = URL.createObjectURL(file)
      let status: UploadStatus = 'pending'
      let errorMessage: string | null = null

      const validationError = validateImageFile(file)
      if (validationError) {
        status = 'error'
        errorMessage = validationError
      }

      newPending.push({
        id: previewUrl,
        file,
        previewUrl,
        status,
        errorMessage,
      })
    }

    setPendingImages((prev) => [...prev, ...newPending])
    // 同じファイルを再選択できるようにする
    e.target.value = ''
  }

  // 外部URL追加ハンドラ
  const handleAddExternalUrl = () => {
    const input = externalUrlInput.trim()
    if (!input) {
      setExternalUrlInputError('URL を入力してください。')
      return
    }

    let url: URL
    try {
      url = new URL(input)
    } catch {
      setExternalUrlInputError('有効な URL 形式で入力してください。')
      return
    }
    if (url.protocol !== 'http:' && url.protocol !== 'https:') {
      setExternalUrlInputError('有効な HTTP または HTTPS の URL を入力してください。')
      return
    }

    setExternalUrlInputError(null)
    setPendingExternalUrls((prev) => [
      ...prev,
      { id: crypto.randomUUID(), url: url.href, status: 'pending', errorMessage: null },
    ])
    setExternalUrlInput('')
  }

  // PendingImage の再試行
  const handleRetryPendingImage = (pendingId: string) => {
    setPendingImages((prev) =>
      prev.map((img) =>
        img.id === pendingId ? { ...img, status: 'pending', errorMessage: null } : img,
      ),
    )
  }

  // PendingImage の削除
  const handleRemovePendingImage = (pendingId: string) => {
    setPendingImages((prev) => {
      const img = prev.find((i) => i.id === pendingId)
      if (img) URL.revokeObjectURL(img.previewUrl)
      return prev.filter((i) => i.id !== pendingId)
    })
  }

  // 外部URL の削除
  const handleRemovePendingExternalUrl = (urlId: string) => {
    setPendingExternalUrls((prev) => prev.filter((u) => u.id !== urlId))
  }

  // 外部URLの再試行
  const handleRetryPendingExternalUrl = (urlId: string) => {
    setPendingExternalUrls((prev) =>
      prev.map((u) =>
        u.id === urlId ? { ...u, status: 'pending', errorMessage: null } : u,
      ),
    )
  }

  // 既存画像の削除
  const handleDeleteExistingImage = (imageId: number) => {
    setDeletedImageIds((prev) => new Set([...prev, imageId]))
  }

  // ---- タグ ----
  // 候補は既存の人物タグのみ（自由入力での付与は不可。候補にない名称は Enter を押しても付与されない）
  const tagChips: TagChip[] = tagItems.map((tag) => ({
    key: String(tag.id),
    label: tag.name,
  }))

  const tagSuggestions: TagChip[] = useMemo(() => {
    const normalized = tagInput.trim().toLowerCase()
    if (!normalized) return []
    return tagOptions
      .filter(
        (option) =>
          !tagItems.some((tag) => tag.id === option.id) &&
          option.name.toLowerCase().includes(normalized),
      )
      .slice(0, MAX_TAG_SUGGESTIONS)
      .map((option) => ({ key: String(option.id), label: option.name }))
  }, [tagInput, tagOptions, tagItems])

  const addTag = (key: string) => {
    const tagId = Number(key)
    const matched = tagOptions.find((option) => option.id === tagId)
    if (matched && !tagItems.some((tag) => tag.id === matched.id)) {
      setTagItems((prev) => [...prev, { id: matched.id, name: matched.name }])
    }
    setTagInput('')
  }

  const handleSave = async () => {
    if (name.trim().length === 0) {
      setNameError('日本語名は必須です。')
      document.getElementById('person-name')?.focus()
      return
    }

    if (!isCreateMode && (personId === null || person === null)) return

    setNameError(null)
    setSaveError(null)
    setIsSaving(true)

    const selectedOption = FRONTEND_GENDER_OPTIONS.find((opt) => opt.label === gender)
    const backendGender = selectedOption ? selectedOption.backendValue : 'Unknown'

    const basicInfo = {
      name: name.trim(),
      englishName: englishName.trim() || null,
      birthday: birthday || null,
      gender: backendGender,
      biography,
    }

    // 画像のアップロードには人物 ID が必要なため、作成モードでは先に人物本体を登録する
    let targetPersonId = isCreateMode ? createdPersonId : personId
    const isFirstCreate = isCreateMode && targetPersonId === null

    if (targetPersonId === null) {
      try {
        const created = await createPerson({ ...basicInfo, imageUrls: [] })
        targetPersonId = created.id
        setCreatedPersonId(created.id)
        setPerson(created)
      } catch (error) {
        setSaveError(
          error instanceof Error ? error.message : '保存に失敗しました。再度お試しください。',
        )
        setIsSaving(false)
        return
      }
    }

    // ファイルアップロード
    const uploadedImages: PersonImage[] = []
    let failedImageCount = 0
    for (const pending of pendingImages) {
      if (pending.status !== 'pending') continue

      setPendingImages((prev) =>
        prev.map((img) => (img.id === pending.id ? { ...img, status: 'uploading' } : img)),
      )

      try {
        const result = await uploadPersonImage(targetPersonId, pending.file)
        uploadedImages.push({ id: result.id, url: result.path, processingStatus: result.processingStatus, processingError: result.processingError })
        setPendingImages((prev) => prev.filter((img) => img.id !== pending.id))
        URL.revokeObjectURL(pending.previewUrl)
      } catch (error) {
        const message =
          error instanceof Error ? error.message : 'アップロードに失敗しました。'
        failedImageCount += 1
        setPendingImages((prev) =>
          prev.map((img) =>
            img.id === pending.id ? { ...img, status: 'error', errorMessage: message } : img,
          ),
        )
      }
    }

    // 外部URL登録
    for (const pending of pendingExternalUrls) {
      if (pending.status !== 'pending') continue

      setPendingExternalUrls((prev) =>
        prev.map((u) => (u.id === pending.id ? { ...u, status: 'uploading' } : u)),
      )

      try {
        const result = await registerExternalImage(targetPersonId, pending.url)
        uploadedImages.push({ id: result.id, url: result.path, processingStatus: result.processingStatus, processingError: result.processingError })
        setPendingExternalUrls((prev) => prev.filter((u) => u.id !== pending.id))
      } catch (error) {
        const message =
          error instanceof Error ? error.message : '外部URL登録に失敗しました。'
        failedImageCount += 1
        setPendingExternalUrls((prev) =>
          prev.map((u) =>
            u.id === pending.id ? { ...u, status: 'error', errorMessage: message } : u,
          ),
        )
      }
    }

    // 登録済み画像を保持し、更新に失敗して再保存する場合も失われないようにする
    if (uploadedImages.length > 0) {
      setPerson((prev) =>
        prev ? { ...prev, imageUrls: [...prev.imageUrls, ...uploadedImages] } : prev,
      )
    }

    // 作成直後で登録できた画像が無く、タグの付与もない場合は追加の更新は不要
    // （PersonRegisterDto にタグは含まれないため、タグがある場合は後続の updatePerson で確定させる）
    if (isFirstCreate && uploadedImages.length === 0 && tagItems.length === 0) {
      setIsSaving(false)
      if (failedImageCount > 0) {
        setSaveError(`人物を登録しましたが、画像を登録できませんでした。${IMAGE_RETRY_HINT}`)
        return
      }
      navigate(`/persons/${targetPersonId}`)
      return
    }

    // 既存画像から削除済みを除外してURLリスト作成
    const existingImageUrls = (person?.imageUrls ?? [])
      .filter((img) => !deletedImageIds.has(img.id))
      .map((img) => ({ id: img.id, path: img.url }))

    const newImageUrls = uploadedImages.map((img) => ({ id: img.id, path: img.url }))

    try {
      const saved = await updatePerson(targetPersonId, {
        id: targetPersonId,
        ...basicInfo,
        imageUrls: [...existingImageUrls, ...newImageUrls],
        tagIds: tagItems.map((tag) => tag.id),
      })

      // 作成モードで画像登録に失敗したものが残る場合は、再試行できるようページに留まる
      if (isCreateMode && failedImageCount > 0) {
        setPerson(saved)
        setSaveError(
          `人物を登録しましたが、一部の画像を登録できませんでした。${IMAGE_RETRY_HINT}`,
        )
        return
      }

      navigate(`/persons/${targetPersonId}`)
    } catch (error) {
      setSaveError(
        error instanceof Error ? error.message : '保存に失敗しました。再度お試しください。',
      )
    } finally {
      setIsSaving(false)
    }
  }

  const handleDiscard = () => {
    if (isCreateMode) {
      // 作成済みの場合はその人物の詳細へ、未作成なら人物一覧へ戻る
      navigate(createdPersonId !== null ? `/persons/${createdPersonId}` : '/people')
      return
    }

    if (personId !== null) {
      navigate(`/persons/${personId}`)
    }
  }

  const handleDelete = async () => {
    if (personId === null || person === null) return

    const confirmed = window.confirm(
      `「${person.name || 'この人物'}」を削除します。この操作は取り消せません。よろしいですか？`,
    )
    if (!confirmed) return

    setDeleteError(null)
    setIsDeleting(true)

    try {
      await deletePerson(personId)
      // 削除成功時はガードを通過させて人物一覧へ戻る
      bypassGuardRef.current = true
      navigate('/people')
    } catch (error) {
      setDeleteError(
        error instanceof Error ? error.message : '削除に失敗しました。再度お試しください。',
      )
      setIsDeleting(false)
    }
  }

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar
        activeKey="people"
        accountName={accountName}
        searchText={searchText}
        onSearchTextChange={setSearchText}
        onLogout={logout}
        onSettingsClick={() => navigate('/settings')}
      />

      <main id="main-content" className="theater-width catalog-editor" tabIndex={-1}>
        {loadError ? (
          <section className="theater-panel catalog-editor-error" role="alert">
            <p>{loadError}</p>
            <button type="button" className="theater-button" onClick={() => void loadData()}>
              再読み込み
            </button>
          </section>
        ) : null}

        {isLoading ? (
          <section className="theater-panel catalog-editor-loading" role="status">
            <p>人物情報を読み込み中...</p>
          </section>
        ) : null}

        {!isLoading && !loadError ? (
          <>
            <CatalogEditorHeader
              title={isCreateMode ? '人物を登録' : '人物を編集'}
              listPath="/people"
              listLabel="人物"
              entity={!isCreateMode && person ? { name: person.name, path: `/persons/${person.id}` } : undefined}
            />

            <div className="catalog-editor-grid">
              <div className="catalog-editor-stack">
                <section className="theater-panel catalog-editor-stack">
                  <h2>基本情報</h2>
                  <div className="catalog-editor-fields">
                    <div className="catalog-editor-field catalog-editor-full">
                      <label htmlFor="person-name">
                        日本語名
                      </label>
                      <input
                        id="person-name"
                        aria-invalid={Boolean(nameError)}
                        aria-describedby={nameError ? 'person-name-error' : undefined}
                        type="text"
                        className={`person-edit-input${nameError ? ' catalog-editor-invalid' : ''}`}
                        value={name}
                        onChange={(e) => {
                          setName(e.target.value)
                          if (nameError) setNameError(null)
                        }}
                      />
                      {nameError ? (
                        <span id="person-name-error" className="catalog-editor-field-error" role="alert">{nameError}</span>
                      ) : null}
                    </div>

                    <div className="catalog-editor-field">
                      <label htmlFor="person-english-name">
                        名前（現地）
                      </label>
                      <input
                        id="person-english-name"
                        type="text"
                        className="person-edit-input"
                        value={englishName}
                        onChange={(e) => setEnglishName(e.target.value)}
                      />
                    </div>

                    <div className="catalog-editor-field">
                      <label htmlFor="person-birthday">
                        生年月日
                      </label>
                      <div className="person-edit-date-wrapper">
                        <input
                          id="person-birthday"
                          type="date"
                          className="person-edit-input person-edit-input--date"
                          value={birthday}
                          onChange={(e) => setBirthday(e.target.value)}
                        />
                      </div>
                    </div>

                    <div className="catalog-editor-field">
                      <label htmlFor="person-gender">
                        性別
                      </label>
                      <select
                        id="person-gender"
                        className="person-edit-select"
                        value={gender}
                        onChange={(e) => setGender(e.target.value)}
                      >
                        {FRONTEND_GENDER_OPTIONS.map((opt) => (
                          <option key={opt.label} value={opt.label}>
                            {opt.label}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div className="catalog-editor-field catalog-editor-full">
                      <TagField
                        id="person-edit-tags"
                        label="タグ"
                        chips={tagChips}
                        inputValue={tagInput}
                        placeholder="タグ名で検索"
                        suggestions={tagSuggestions}
                        onInputChange={setTagInput}
                        onSelectSuggestion={addTag}
                        onRemoveChip={(key) =>
                          setTagItems((prev) => prev.filter((tag) => String(tag.id) !== key))
                        }
                      />
                      {tagOptionsError ? (
                        <span className="catalog-editor-field-error">{tagOptionsError}</span>
                      ) : tagOptions.length === 0 ? (
                        <span className="catalog-editor-help">
                          人物タグが登録されていません。タグ管理ページから追加してください。
                        </span>
                      ) : null}
                    </div>
                  </div>
                </section>

                <section className="theater-panel catalog-editor-stack">
                  <h2>略歴</h2>
                  <textarea
                    aria-label="人物紹介"
                    rows={6}
                    maxLength={2000}
                    value={biography}
                    onChange={(e) => setBiography(e.target.value)}
                  />
                  <div className="person-edit-char-count">
                    <span>{biography.length} / 2000</span>
                  </div>
                </section>
              </div>
              <div className="catalog-editor-stack">
                <section className="theater-panel catalog-editor-stack">
                    <h2>人物画像</h2>

                    {!(person?.imageUrls.some((image) => !deletedImageIds.has(image.id))) &&
                    pendingImages.length === 0 && pendingExternalUrls.length === 0 ? (
                      <p className="catalog-editor-empty">画像が登録されていません。</p>
                    ) : null}

                    {/* 既存登録済み画像 */}
                    <div className="person-edit-gallery">
                      {person?.imageUrls
                        .filter((img) => !deletedImageIds.has(img.id))
                        .map((img) => (
                          <div key={img.id} className="person-edit-gallery-item">
                            <ProcessingImage imageId={img.id} processingStatus={img.processingStatus} processingError={img.processingError} src={img.url} alt="プロフィール画像" onError={handleImageError} />
                            <button
                              type="button"
                              className="theater-icon-button catalog-editor-danger-button"
                              onClick={() => handleDeleteExistingImage(img.id)}
                              aria-label="画像を削除"
                            >
                              ×
                            </button>
                          </div>
                        ))}

                      {/* アップロード待ち・エラー画像プレビュー */}
                      {pendingImages.map((pending) => (
                        <div
                          key={pending.id}
                          className={`person-edit-gallery-item person-edit-gallery-item--pending${pending.status === 'error' ? ' person-edit-gallery-item--error' : ''}`}
                        >
                          <img src={pending.previewUrl} alt="プロフィール画像のプレビュー" />
                          {pending.status === 'uploading' ? (
                            <div className="person-edit-gallery-uploading">アップロード中...</div>
                          ) : null}
                          {pending.status === 'error' ? (
                            <div className="person-edit-gallery-error-overlay">
                              <p className="person-edit-gallery-error-msg">{pending.errorMessage}</p>
                              <button
                                type="button"
                                className="theater-button"
                                onClick={() => handleRetryPendingImage(pending.id)}
                              >
                                再試行
                              </button>
                            </div>
                          ) : null}
                          <button
                            type="button"
                            className="theater-icon-button catalog-editor-danger-button"
                            onClick={() => handleRemovePendingImage(pending.id)}
                            aria-label="削除"
                          >
                            ×
                          </button>
                        </div>
                      ))}

                      {/* 外部URLプレビュー */}
                      {pendingExternalUrls.map((pending) => (
                        <div
                          key={pending.id}
                          className={`person-edit-gallery-item person-edit-gallery-item--pending${pending.status === 'error' ? ' person-edit-gallery-item--error' : ''}`}
                        >
                          <img src={pending.url} alt="プロフィール画像のプレビュー" onError={handleImageError} />
                          {pending.status === 'uploading' ? (
                            <div className="person-edit-gallery-uploading">登録中...</div>
                          ) : null}
                          {pending.status === 'error' ? (
                            <div className="person-edit-gallery-error-overlay">
                              <p className="person-edit-gallery-error-msg">{pending.errorMessage}</p>
                              <button
                                type="button"
                                className="theater-button"
                                onClick={() => handleRetryPendingExternalUrl(pending.id)}
                              >
                                再試行
                              </button>
                            </div>
                          ) : null}
                          <button
                            type="button"
                            className="theater-icon-button catalog-editor-danger-button"
                            onClick={() => handleRemovePendingExternalUrl(pending.id)}
                            aria-label="削除"
                          >
                            ×
                          </button>
                        </div>
                      ))}

                    </div>

                    {/* ファイルアップロードUI */}
                    <div className="catalog-editor-field">
                      <label htmlFor="person-edit-image-file">画像ファイル</label>
                      <input
                        id="person-edit-image-file"
                        type="file"
                        accept={IMAGE_ACCEPT}
                        multiple
                        onChange={handleFileChange}
                      />
                    </div>

                    {/* 外部URL入力UI */}
                    <div className="catalog-editor-field">
                      <label htmlFor="person-edit-image-url">画像のURL</label>
                      <div className="person-edit-external-url-row">
                        <input
                          type="url"
                          id="person-edit-image-url"
                          className={`person-edit-input person-edit-external-url-input${externalUrlInputError ? ' catalog-editor-invalid' : ''}`}
                          placeholder="https://…"
                          value={externalUrlInput}
                          onChange={(e) => {
                            setExternalUrlInput(e.target.value)
                            if (externalUrlInputError) setExternalUrlInputError(null)
                          }}
                          onKeyDown={(e) => {
                            if (e.key === 'Enter') handleAddExternalUrl()
                          }}
                        />
                        <button
                          type="button"
                          className="theater-button"
                          onClick={handleAddExternalUrl}
                        >
                          URLから画像を追加
                        </button>
                      </div>
                      {externalUrlInputError ? (
                        <p className="catalog-editor-field-error">{externalUrlInputError}</p>
                      ) : null}
                    </div>
                  </section>

                {/* 危険な操作（作成モードでは削除対象が無いため表示しない） */}
                {!isCreateMode ? (
                  <section className="theater-panel catalog-editor-stack catalog-editor-danger">
                    <h2>人物を削除</h2>
                    <div className="person-edit-danger-body">
                      <div className="person-edit-danger-text">
                        <p>
                          人物とそれに紐づくクレジット・レビュー・画像がすべて削除されます。この操作は取り消せません。
                        </p>
                        {deleteError ? (
                          <p className="catalog-editor-field-error" role="alert">
                            {deleteError}
                          </p>
                        ) : null}
                      </div>
                      <button
                        type="button"
                        className="theater-button catalog-editor-danger-button"
                        onClick={() => void handleDelete()}
                        disabled={isSaving || isDeleting}
                      >
                        {isDeleting ? '削除中...' : '削除の確認'}
                      </button>
                    </div>
                  </section>
                ) : null}
              </div>
            </div>

            {saveError ? (
              <div className="theater-panel catalog-editor-save-error" role="alert">
                <p>{saveError}</p>
              </div>
            ) : null}

            <div className="catalog-editor-actions">
              {hasDraft && <span className="catalog-editor-help" role="status">未保存の変更があります</span>}
              <button
                type="button"
                className="theater-button"
                onClick={handleDiscard}
                disabled={isSaving || isDeleting}
              >
                キャンセル
              </button>
              <button
                type="button"
                className="theater-button theater-button-primary"
                onClick={() => void handleSave()}
                disabled={isSaving || isDeleting}
              >
                {isSaving ? '保存中...' : isCreateMode ? '人物を登録' : '変更を保存'}
              </button>
            </div>
          </>
        ) : null}
      </main>

      <Footer />
    </div>
  )
}

