import { CatalogEditorHeader } from '../components/catalog-edit/CatalogEditorHeader'
import { ProcessingImage } from '../components/common/ProcessingImage'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Link, useBlocker, useNavigate, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { useDocumentDraft } from '../auth/documentAccess'
import { Footer } from '../components/main/Footer'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { buildPageTitle } from '../config/appConfig'
import {
  CastStaffDialog,
  type CastStaffDialogResult,
  type CastStaffRoleType,
} from '../components/movie-edit/CastStaffDialog'
import {
  countryCodeToJapaneseLabel,
  languageCodeToJapaneseLabel,
  suggestCountries,
  suggestLanguages,
} from '../constants/localization'
import {
  EXTERNAL_PROVIDER_OPTIONS,
  IMAGE_TYPE_OPTIONS,
  creditRoleToLabel,
  externalProviderKeyToLabel,
} from '../constants/movieEditOptions'
import type { MovieEditDetail, MovieSeriesRef, MovieTagRef } from '../models/movie'
import type { PersonSearchCandidate } from '../models/person'
import type { SeriesListItem } from '../models/series'
import type { TagItem } from '../models/tag'
import { createGenresBulk, searchGenres, type GenreOption } from '../services/genreService'
import { fetchSeries } from '../services/seriesService'
import { fetchTags } from '../services/tagService'
import { ApiError } from '../services/httpClient'
import {
  addMovieCredit,
  addMovieExternalId,
  createMovie,
  deleteMovie,
  getMovieEditDetail,
  removeMovieCredit,
  removeMovieExternalId,
  updateMovieBasicInfo,
} from '../services/movieService'
import { handleImageError, IMAGE_ACCEPT } from '../constants/image'
import { useMovieImageEditor } from '../hooks/useMovieImageEditor'
import { MAX_TAG_SUGGESTIONS, TagField, type TagChip } from '../components/common/TagField'
import '../styles/collection.css'
import '../styles/catalog-editor.css'

// スタッフ・キャスト追加/編集ダイアログの状態
interface CreditDialogState {
  mode: 'add' | 'edit'
  roleType: CastStaffRoleType
  person: PersonSearchCandidate | null
  positionRole: string
  characterName: string
  editingPersonId?: number
  editingRole?: string
}

// 基本情報フォームのダーティ比較用スナップショット
interface BasicInfoSnapshot {
  title: string
  originalTitle: string
  releaseYear: string
  runtime: string
  countries: string[]
  languages: string[]
  genreNames: string[]
  seriesIds: number[]
  tagIds: number[]
  overview: string
}

// 新規登録モードの初期状態（空の映画）
const createEmptyMovie = (): MovieEditDetail => ({
  id: 0,
  title: '',
  originalTitle: '',
  releasedDate: '',
  runtime: null,
  countries: [],
  languages: [],
  genres: [],
  series: [],
  overview: '',
  images: [],
  tags: [],
  castCredits: [],
  crewCredits: [],
  externalIds: [],
})

interface MovieEditPageProps {
  /** create の場合は新規登録モード（映画未作成）として表示する */
  mode?: 'edit' | 'create'
}

export const MovieEditPage = ({ mode = 'edit' }: MovieEditPageProps) => {
  const { id } = useParams()
  const { accountName, logout } = useAuth()
  const navigate = useNavigate()
  const [searchText, setSearchText] = useState('')

  const [movie, setMovie] = useState<MovieEditDetail | null>(null)
  const [isLoading, setIsLoading] = useState(true)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [notFound, setNotFound] = useState(false)

  // 基本情報フォーム
  const [title, setTitle] = useState('')
  const [originalTitle, setOriginalTitle] = useState('')
  const [releaseYear, setReleaseYear] = useState('')
  const [runtime, setRuntime] = useState('')
  const [countries, setCountries] = useState<string[]>([])
  const [languages, setLanguages] = useState<string[]>([])
  const [genreNames, setGenreNames] = useState<string[]>([])
  const [seriesItems, setSeriesItems] = useState<MovieSeriesRef[]>([])
  const [tagItems, setTagItems] = useState<MovieTagRef[]>([])
  const [overview, setOverview] = useState('')
  const [initialSnapshot, setInitialSnapshot] = useState<BasicInfoSnapshot | null>(null)

  const [countryInput, setCountryInput] = useState('')
  const [languageInput, setLanguageInput] = useState('')
  const [genreInput, setGenreInput] = useState('')
  const [seriesInput, setSeriesInput] = useState('')
  const [tagInput, setTagInput] = useState('')

  const [genreOptions, setGenreOptions] = useState<GenreOption[]>([])
  const [seriesOptions, setSeriesOptions] = useState<SeriesListItem[]>([])
  const [tagOptions, setTagOptions] = useState<TagItem[]>([])
  const [tagOptionsError, setTagOptionsError] = useState<string | null>(null)

  const [titleError, setTitleError] = useState<string | null>(null)
  const [runtimeError, setRuntimeError] = useState<string | null>(null)
  const [saveError, setSaveError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)

  // 映画削除
  const [isDeleting, setIsDeleting] = useState(false)
  const [deleteError, setDeleteError] = useState<string | null>(null)

  // スタッフ・キャスト
  const [creditDialog, setCreditDialog] = useState<CreditDialogState | null>(null)
  const [creditError, setCreditError] = useState<string | null>(null)

  // 外部メタデータ
  const [externalProvider, setExternalProvider] = useState(
    EXTERNAL_PROVIDER_OPTIONS[0].value,
  )
  const [externalIdInput, setExternalIdInput] = useState('')
  const [externalError, setExternalError] = useState<string | null>(null)
  const [isAddingExternalId, setIsAddingExternalId] = useState(false)

  // メディアギャラリー
  const [isDraggingOver, setIsDraggingOver] = useState(false)
  const imageFileInputRef = useRef<HTMLInputElement>(null)

  // 新規登録モード用の状態（登録完了後は編集モードとして継続する）
  const [createdMovieId, setCreatedMovieId] = useState<number | null>(null)
  const pendingExternalIdRef = useRef(-1)

  // 保存成功後・破棄確定後にナビゲーションガードを無効化するためのフラグ
  const bypassGuardRef = useRef(false)

  const movieId = useMemo(() => {
    // 新規登録モードでは登録が完了するまで対象の映画 ID を持たない
    if (createdMovieId !== null) {
      return createdMovieId
    }
    if (mode === 'create') {
      return null
    }

    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id, mode, createdMovieId])

  const isCreateMode = mode === 'create' && createdMovieId === null

  const {
    images,
    hasPendingImages,
    imageUrlInput,
    changeImageUrl,
    urlImageType,
    setUrlImageType,
    uploadImageType,
    setUploadImageType,
    galleryError,
    isGalleryLocked,
    isAddingImageUrl,
    uploadingFileNames,
    deletingImageIds,
    updatingImageTypeIds,
    resetImages,
    submitPendingImages,
    handleAddImageUrl,
    addImageFiles,
    handleDeleteImage,
    handleImageTypeChange,
  } = useMovieImageEditor({ movieId, movieTitle: movie?.title ?? '', isCreateMode, isSaving })

  const currentSnapshot: BasicInfoSnapshot = {
    title,
    originalTitle,
    releaseYear,
    runtime,
    countries,
    languages,
    genreNames,
    seriesIds: seriesItems.map((series) => series.id),
    tagIds: tagItems.map((tag) => tag.id),
    overview,
  }

  const isDirty =
    hasPendingImages ||
    (initialSnapshot !== null &&
      JSON.stringify(currentSnapshot) !== JSON.stringify(initialSnapshot))

  const hasDraft = isDirty || Boolean(countryInput || languageInput || genreInput || seriesInput || tagInput ||
    externalIdInput || imageUrlInput || creditDialog)
  useDocumentDraft(hasDraft)

  // ブラウザバック・リロード時の未保存ガード
  useEffect(() => {
    if (!isDirty) return

    const handler = (e: BeforeUnloadEvent) => {
      e.preventDefault()
      e.returnValue = ''
    }
    window.addEventListener('beforeunload', handler)
    return () => window.removeEventListener('beforeunload', handler)
  }, [isDirty])

  // React Router のナビゲーションガード
  const blocker = useBlocker(() => isDirty && !bypassGuardRef.current)

  useEffect(() => {
    if (blocker.state === 'blocked') {
      const confirmed = window.confirm('変更を破棄しますか？')
      if (confirmed) {
        blocker.proceed()
      } else {
        blocker.reset()
      }
    }
  }, [blocker])

  const applyBasicInfo = useCallback((detail: MovieEditDetail) => {
    const year = detail.releasedDate.trim().slice(0, 4)
    const snapshot: BasicInfoSnapshot = {
      title: detail.title,
      originalTitle: detail.originalTitle,
      releaseYear: year,
      runtime: detail.runtime !== null ? String(detail.runtime) : '',
      countries: detail.countries,
      languages: detail.languages,
      genreNames: detail.genres.map((genre) => genre.name),
      seriesIds: detail.series.map((series) => series.id),
      tagIds: detail.tags.map((tag) => tag.id),
      overview: detail.overview,
    }

    setTitle(snapshot.title)
    setOriginalTitle(snapshot.originalTitle)
    setReleaseYear(snapshot.releaseYear)
    setRuntime(snapshot.runtime)
    setCountries(snapshot.countries)
    setLanguages(snapshot.languages)
    setGenreNames(snapshot.genreNames)
    setSeriesItems(detail.series)
    setTagItems(detail.tags)
    setOverview(snapshot.overview)
    setInitialSnapshot(snapshot)
  }, [])

  // ジャンル候補は取得失敗しても編集自体は継続できるようにする
  const loadGenreOptions = useCallback(async () => {
    try {
      setGenreOptions(await searchGenres())
    } catch {
      setGenreOptions([])
    }
  }, [])

  // シリーズ候補は取得失敗しても編集自体は継続できるようにする
  const loadSeriesOptions = useCallback(async () => {
    try {
      setSeriesOptions(await fetchSeries())
    } catch {
      setSeriesOptions([])
    }
  }, [])

  // タグ候補の取得に失敗した場合はタグ欄のみエラー状態にし、他項目の編集・保存は妨げない
  const loadTagOptions = useCallback(async () => {
    try {
      setTagOptions(await fetchTags('Movie'))
      setTagOptionsError(null)
    } catch {
      setTagOptions([])
      setTagOptionsError('タグ候補の取得に失敗しました。')
    }
  }, [])

  const loadData = useCallback(async () => {
    if (isCreateMode) {
      const empty = createEmptyMovie()
      setMovie(empty)
      applyBasicInfo(empty)
      resetImages(empty.images)
      await loadGenreOptions()
      await loadSeriesOptions()
      await loadTagOptions()
      setLoadError(null)
      setNotFound(false)
      setIsLoading(false)
      return
    }

    if (movieId === null) {
      setNotFound(true)
      setIsLoading(false)
      return
    }

    setIsLoading(true)
    setLoadError(null)
    setNotFound(false)

    try {
      const detail = await getMovieEditDetail(movieId)
      setMovie(detail)
      applyBasicInfo(detail)
      resetImages(detail.images)

      await loadGenreOptions()
      await loadSeriesOptions()
      await loadTagOptions()
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) {
        setNotFound(true)
      } else {
        setLoadError(
          error instanceof Error ? error.message : '映画情報の取得に失敗しました。',
        )
      }
    } finally {
      setIsLoading(false)
    }
  }, [
    movieId,
    applyBasicInfo,
    isCreateMode,
    loadGenreOptions,
    loadSeriesOptions,
    loadTagOptions,
    resetImages,
  ])

  useEffect(() => {
    const timerId = window.setTimeout(() => {
      void loadData()
    }, 0)
    return () => window.clearTimeout(timerId)
  }, [loadData])

  useEffect(() => {
    document.title = buildPageTitle(isCreateMode ? '映画を登録' : '映画を編集')
  }, [isCreateMode])

  // ---- 制作国タグ ----
  const countryChips: TagChip[] = countries.map((code) => ({
    key: code,
    label: countryCodeToJapaneseLabel(code),
  }))

  const countrySuggestions: TagChip[] = useMemo(() => {
    return suggestCountries(countryInput)
      .filter(
        (suggestion) =>
          !countries.some((code) => code.toUpperCase() === suggestion.code.toUpperCase()),
      )
      .slice(0, MAX_TAG_SUGGESTIONS)
      .map((suggestion) => ({ key: suggestion.code, label: suggestion.label }))
  }, [countryInput, countries])

  const addCountry = (code: string) => {
    if (!countries.some((existing) => existing.toUpperCase() === code.toUpperCase())) {
      setCountries((prev) => [...prev, code])
    }
    setCountryInput('')
  }

  const commitCountryFreeText = () => {
    const normalized = countryInput.trim().toLowerCase()
    if (!normalized) return
    const matched = suggestCountries(normalized).find(
      (suggestion) =>
        suggestion.code.toLowerCase() === normalized ||
        suggestion.label.toLowerCase() === normalized,
    )
    if (matched) {
      addCountry(matched.code)
    }
  }

  // ---- 言語タグ ----
  const languageChips: TagChip[] = languages.map((code) => ({
    key: code,
    label: languageCodeToJapaneseLabel(code),
  }))

  const languageSuggestions: TagChip[] = useMemo(() => {
    return suggestLanguages(languageInput)
      .filter(
        (suggestion) =>
          !languages.some((code) => code.toLowerCase() === suggestion.code.toLowerCase()),
      )
      .slice(0, MAX_TAG_SUGGESTIONS)
      .map((suggestion) => ({ key: suggestion.code, label: suggestion.label }))
  }, [languageInput, languages])

  const addLanguage = (code: string) => {
    if (!languages.some((existing) => existing.toLowerCase() === code.toLowerCase())) {
      setLanguages((prev) => [...prev, code])
    }
    setLanguageInput('')
  }

  const commitLanguageFreeText = () => {
    const normalized = languageInput.trim().toLowerCase()
    if (!normalized) return
    const matched = suggestLanguages(normalized).find(
      (suggestion) =>
        suggestion.code === normalized || suggestion.label.toLowerCase() === normalized,
    )
    if (matched) {
      addLanguage(matched.code)
    }
  }

  // ---- ジャンルタグ ----
  const genreChips: TagChip[] = genreNames.map((name) => ({ key: name, label: name }))

  const genreSuggestions: TagChip[] = useMemo(() => {
    const normalized = genreInput.trim().toLowerCase()
    if (!normalized) return []
    return genreOptions
      .filter(
        (option) =>
          !genreNames.some((name) => name.toLowerCase() === option.name.toLowerCase()) &&
          option.name.toLowerCase().includes(normalized),
      )
      .slice(0, MAX_TAG_SUGGESTIONS)
      .map((option) => ({ key: option.name, label: option.name }))
  }, [genreInput, genreOptions, genreNames])

  const addGenre = (name: string) => {
    const trimmed = name.trim()
    if (
      trimmed &&
      !genreNames.some((existing) => existing.toLowerCase() === trimmed.toLowerCase())
    ) {
      setGenreNames((prev) => [...prev, trimmed])
    }
    setGenreInput('')
  }

  // ---- シリーズタグ ----
  // シリーズは新規作成せず、既存シリーズの候補から選択して紐付ける
  const seriesChips: TagChip[] = seriesItems.map((series) => ({
    key: String(series.id),
    label: series.name,
  }))

  const seriesSuggestions: TagChip[] = useMemo(() => {
    const normalized = seriesInput.trim().toLowerCase()
    if (!normalized) return []
    return seriesOptions
      .filter(
        (option) =>
          !seriesItems.some((series) => series.id === option.id) &&
          option.name.toLowerCase().includes(normalized),
      )
      .slice(0, MAX_TAG_SUGGESTIONS)
      .map((option) => ({ key: String(option.id), label: option.name }))
  }, [seriesInput, seriesOptions, seriesItems])

  const addSeries = (key: string) => {
    const seriesId = Number(key)
    const matched = seriesOptions.find((option) => option.id === seriesId)
    if (matched && !seriesItems.some((series) => series.id === matched.id)) {
      setSeriesItems((prev) => [...prev, { id: matched.id, name: matched.name }])
    }
    setSeriesInput('')
  }

  // ---- 映画タグ ----
  // 候補は既存の映画タグのみ（自由入力での付与は不可。候補にない名称は Enter を押しても付与されない）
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

  // ---- 保存・破棄 ----
  const buildReleasedDate = (): string | null => {
    const yearText = releaseYear.trim()
    if (!yearText) {
      // 空欄は null 送信（バックエンドは既存値を保持する）
      return null
    }

    const year = Number(yearText)
    const existing = movie?.releasedDate.trim() ?? ''
    // 既存日付の月日を保持して年のみ差し替える。既存日付がない場合は 1月1日 を使う
    const monthDay = /^\d{4}-\d{2}-\d{2}/.test(existing) ? existing.slice(4, 10) : '-01-01'
    return `${String(year).padStart(4, '0')}${monthDay}`
  }

  const resolveGenreIds = async (): Promise<number[]> => {
    const resolved: number[] = []
    const unknownNames: string[] = []

    for (const name of genreNames) {
      const matched = genreOptions.find(
        (option) => option.name.toLowerCase() === name.toLowerCase(),
      )
      if (matched) {
        resolved.push(matched.id)
      } else {
        unknownNames.push(name)
      }
    }

    if (unknownNames.length > 0) {
      // 未登録のジャンル名は一括作成してから ID に解決する
      const created = await createGenresBulk(unknownNames)
      setGenreOptions((prev) => [...prev, ...created])
      for (const name of unknownNames) {
        const matched = created.find(
          (option) => option.name.toLowerCase() === name.toLowerCase(),
        )
        if (matched) {
          resolved.push(matched.id)
        }
      }
    }

    return resolved
  }

  const handleSave = async () => {
    if (movie === null || isSaving) return
    if (!isCreateMode && movieId === null) return

    if (title.trim().length === 0) {
      setTitleError('邦題は必須です。')
      document.getElementById('movie-edit-title')?.focus()
      return
    }
    setTitleError(null)

    const runtimeText = runtime.trim()
    let runtimeValue: number | null = null
    if (runtimeText) {
      const parsed = Number(runtimeText)
      if (!Number.isInteger(parsed) || parsed < 0) {
        setRuntimeError('上映時間は 0 以上の整数で入力してください。')
        document.getElementById('movie-edit-runtime')?.focus()
        return
      }
      runtimeValue = parsed
    }
    setRuntimeError(null)

    const yearText = releaseYear.trim()
    if (yearText && (!/^\d{1,4}$/.test(yearText) || Number(yearText) <= 0)) {
      setSaveError('リリース年は正の整数で入力してください。')
      return
    }

    setSaveError(null)
    setIsSaving(true)

    try {
      const genreIds = await resolveGenreIds()
      const basicInfo = {
        title: title.trim(),
        originalTitle: originalTitle.trim(),
        releasedDate: buildReleasedDate(),
        runtime: runtimeValue,
        countries,
        languages,
        genreIds,
        seriesIds: seriesItems.map((series) => series.id),
        tagIds: tagItems.map((tag) => tag.id),
        overview,
      }

      if (isCreateMode) {
        const created = await createMovie({
          ...basicInfo,
          credits: {
            cast: movie.castCredits.map((credit) => ({
              personId: credit.personId,
              characterName: credit.characterName,
            })),
            crew: movie.crewCredits.map((credit) => ({
              personId: credit.personId,
              job: credit.job,
            })),
          },
          externalIds: movie.externalIds.map((external) => ({
            provider:
              EXTERNAL_PROVIDER_OPTIONS.find((option) => option.key === external.provider)
                ?.value ?? external.provider,
            externalId: external.externalId,
          })),
        })

        if (!(await submitPendingImages(created.id))) {
          // 画像の部分失敗後は作成済みの映画を編集する
          setIsLoading(true)
          setCreatedMovieId(created.id)
          setSaveError(
            '映画を登録しましたが、一部の画像を登録できませんでした。画像を追加し直してください。',
          )
          return
        }

        bypassGuardRef.current = true
        navigate(`/movies/${created.id}`)
        return
      }

      if (movieId === null) return

      await updateMovieBasicInfo(movieId, basicInfo)

      // 保存成功時はガードを通過させて詳細ページへ戻る
      bypassGuardRef.current = true
      navigate(`/movies/${movieId}`)
    } catch (error) {
      setSaveError(
        error instanceof Error
          ? error.message
          : isCreateMode
            ? '登録に失敗しました。再度お試しください。'
            : '保存に失敗しました。再度お試しください。',
      )
    } finally {
      setIsSaving(false)
    }
  }

  const handleDiscard = () => {
    if (isDirty && !window.confirm('変更を破棄しますか？')) {
      return
    }

    bypassGuardRef.current = true

    if (isCreateMode) {
      // 新規登録モードでは呼び出し元の映画登録ページへ戻る
      navigate('/settings/movie-registration')
      return
    }

    if (movieId === null) {
      navigate('/movies')
      return
    }

    navigate(`/movies/${movieId}`)
  }

  const handleDelete = async () => {
    if (movieId === null || movie === null) return

    const confirmed = window.confirm(
      `「${movie.title || 'この映画'}」を削除します。この操作は取り消せません。よろしいですか？`,
    )
    if (!confirmed) return

    setDeleteError(null)
    setIsDeleting(true)

    try {
      await deleteMovie(movieId)
      // 削除成功時はガードを通過させて映画一覧へ戻る
      bypassGuardRef.current = true
      navigate('/movies')
    } catch (error) {
      setDeleteError(
        error instanceof Error ? error.message : '削除に失敗しました。再度お試しください。',
      )
      setIsDeleting(false)
    }
  }

  // ---- スタッフ・キャスト ----
  const reloadServerState = useCallback(async () => {
    if (movieId === null) return
    try {
      const detail = await getMovieEditDetail(movieId)
      setMovie((prev) =>
        prev
          ? {
              ...prev,
              castCredits: detail.castCredits,
              crewCredits: detail.crewCredits,
              externalIds: detail.externalIds,
            }
          : detail,
      )
    } catch {
      // 再取得失敗時は現状の表示を維持する
    }
  }, [movieId])

  // 新規登録モードではクレジットを即時保存せず、ローカルに保持して登録時に送信する
  const stageCredit = (result: CastStaffDialogResult, dialog: CreditDialogState) => {
    const isCast = result.role === 'Cast'

    setMovie((prev) => {
      if (!prev) return prev

      // 編集時は元のクレジットを取り除いてから追加する
      const castCredits =
        dialog.mode === 'edit' && dialog.editingRole === 'Cast'
          ? prev.castCredits.filter((credit) => credit.personId !== dialog.editingPersonId)
          : prev.castCredits
      const crewCredits =
        dialog.mode === 'edit' && dialog.editingRole !== 'Cast'
          ? prev.crewCredits.filter(
              (credit) =>
                !(
                  credit.personId === dialog.editingPersonId &&
                  credit.job === dialog.editingRole
                ),
            )
          : prev.crewCredits

      if (isCast) {
        return {
          ...prev,
          castCredits: [
            ...castCredits,
            {
              personId: result.personId,
              personName: result.personName,
              personImageUrl: result.personImageUrl,
              characterName: result.characterName,
            },
          ],
          crewCredits,
        }
      }

      return {
        ...prev,
        castCredits,
        crewCredits: [
          ...crewCredits,
          {
            personId: result.personId,
            personName: result.personName,
            personImageUrl: result.personImageUrl,
            job: result.role,
          },
        ],
      }
    })
  }

  const handleCreditDialogSubmit = async (result: CastStaffDialogResult) => {
    if (creditDialog === null) return

    if (isCreateMode) {
      // 編集対象そのものへの上書きは重複とみなさない
      const isSameAsEditing =
        creditDialog.mode === 'edit' &&
        creditDialog.editingPersonId === result.personId &&
        creditDialog.editingRole === result.role
      const isDuplicated =
        !isSameAsEditing &&
        (result.role === 'Cast'
          ? (movie?.castCredits ?? []).some(
              (credit) => credit.personId === result.personId,
            )
          : (movie?.crewCredits ?? []).some(
              (credit) =>
                credit.personId === result.personId && credit.job === result.role,
            ))

      if (isDuplicated) {
        throw new Error('同じ人物・ロールのクレジットは既に追加されています。')
      }

      stageCredit(result, creditDialog)
      setCreditError(null)
      setCreditDialog(null)
      return
    }

    if (movieId === null) return

    try {
      // 編集は既存クレジットの DELETE → 新クレジットの POST の2ステップ
      if (
        creditDialog.mode === 'edit' &&
        creditDialog.editingPersonId !== undefined &&
        creditDialog.editingRole
      ) {
        await removeMovieCredit(
          movieId,
          creditDialog.editingPersonId,
          creditDialog.editingRole,
        )
      }

      const updated = await addMovieCredit(movieId, {
        personId: result.personId,
        role: result.role,
        characterName: result.characterName,
      })
      setMovie((prev) =>
        prev
          ? { ...prev, castCredits: updated.castCredits, crewCredits: updated.crewCredits }
          : updated,
      )
      setCreditError(null)
      setCreditDialog(null)
    } catch (error) {
      // DELETE 後に POST が失敗した場合に備えて一覧をサーバー状態に整合させる
      await reloadServerState()
      throw error
    }
  }

  const removeCreditFromState = (personId: number, role: string) => {
    setMovie((prev) => {
      if (!prev) return prev
      if (role === 'Cast') {
        return {
          ...prev,
          castCredits: prev.castCredits.filter((credit) => credit.personId !== personId),
        }
      }
      return {
        ...prev,
        crewCredits: prev.crewCredits.filter(
          (credit) => !(credit.personId === personId && credit.job === role),
        ),
      }
    })
  }

  const handleDeleteCredit = async (personId: number, role: string) => {
    setCreditError(null)

    if (isCreateMode) {
      removeCreditFromState(personId, role)
      return
    }

    if (movieId === null) return

    try {
      await removeMovieCredit(movieId, personId, role)
      removeCreditFromState(personId, role)
    } catch (error) {
      setCreditError(
        error instanceof Error ? error.message : 'クレジットの削除に失敗しました。',
      )
    }
  }

  // ---- 外部メタデータ ----
  const handleAddExternalId = async () => {
    if (movie === null) return
    if (!isCreateMode && movieId === null) return

    const trimmedId = externalIdInput.trim()
    if (!trimmedId) {
      setExternalError('ID を入力してください。')
      return
    }

    const selectedOption = EXTERNAL_PROVIDER_OPTIONS.find(
      (option) => option.value === externalProvider,
    )
    if (!selectedOption) return

    // 同一サービスの重複はフロントエンドでも弾く
    if (movie.externalIds.some((external) => external.provider === selectedOption.key)) {
      setExternalError(`${selectedOption.label} の外部IDは既に登録されています。`)
      return
    }

    setExternalError(null)

    if (isCreateMode) {
      // 新規登録モードでは即時保存せず、仮 ID を採番してローカルに保持する
      setMovie((prev) =>
        prev
          ? {
              ...prev,
              externalIds: [
                ...prev.externalIds,
                {
                  id: pendingExternalIdRef.current--,
                  provider: selectedOption.key,
                  externalId: trimmedId,
                },
              ],
            }
          : prev,
      )
      setExternalIdInput('')
      return
    }

    if (movieId === null) return

    setIsAddingExternalId(true)

    try {
      const updated = await addMovieExternalId(movieId, {
        provider: selectedOption.value,
        externalId: trimmedId,
      })
      setMovie((prev) => (prev ? { ...prev, externalIds: updated.externalIds } : updated))
      setExternalIdInput('')
    } catch (error) {
      setExternalError(
        error instanceof Error ? error.message : '外部メタデータの追加に失敗しました。',
      )
    } finally {
      setIsAddingExternalId(false)
    }
  }

  const handleImageFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = e.target.files ? Array.from(e.target.files) : []
    // 同じファイルを再選択できるようにする
    e.target.value = ''
    void addImageFiles(files)
  }

  const handleImageDrop = (e: React.DragEvent<HTMLButtonElement>) => {
    e.preventDefault()
    setIsDraggingOver(false)
    const files = Array.from(e.dataTransfer.files)
    void addImageFiles(files)
  }

  const removeExternalIdFromState = (externalServiceIdId: number) => {
    setMovie((prev) =>
      prev
        ? {
            ...prev,
            externalIds: prev.externalIds.filter(
              (external) => external.id !== externalServiceIdId,
            ),
          }
        : prev,
    )
  }

  const handleDeleteExternalId = async (externalServiceIdId: number) => {
    setExternalError(null)

    if (isCreateMode) {
      removeExternalIdFromState(externalServiceIdId)
      return
    }

    if (movieId === null) return

    try {
      await removeMovieExternalId(movieId, externalServiceIdId)
      removeExternalIdFromState(externalServiceIdId)
    } catch (error) {
      setExternalError(
        error instanceof Error ? error.message : '外部メタデータの削除に失敗しました。',
      )
    }
  }

  const credits = [
    ...(movie?.crewCredits ?? []).map((credit) => ({
      person: { id: credit.personId, name: credit.personName, primaryImageUrl: credit.personImageUrl },
      roleType: 'staff' as const,
      role: credit.job,
      characterName: '',
    })),
    ...(movie?.castCredits ?? []).map((credit) => ({
      person: { id: credit.personId, name: credit.personName, primaryImageUrl: credit.personImageUrl },
      roleType: 'cast' as const,
      role: 'Cast',
      characterName: credit.characterName,
    })),
  ]

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar
        activeKey="movies"
        accountName={accountName}
        searchText={searchText}
        onSearchTextChange={setSearchText}
        onLogout={logout}
        onSettingsClick={() => navigate('/settings')}
      />

      <main id="main-content" className="theater-width catalog-editor" tabIndex={-1}>
        {notFound ? (
          <section className="theater-panel catalog-editor-error" role="alert">
            <h1>404</h1>
            <p>指定された映画が見つかりません。</p>
            <button type="button" className="theater-button" onClick={() => navigate('/movies')}>
              映画一覧へ戻る
            </button>
          </section>
        ) : null}

        {!notFound && loadError ? (
          <section className="theater-panel catalog-editor-error" role="alert">
            <p>{loadError}</p>
            <button type="button" className="theater-button" onClick={() => void loadData()}>
              再読み込み
            </button>
          </section>
        ) : null}

        {isLoading ? (
          <section className="theater-panel catalog-editor-loading" role="status">
            <p>映画情報を読み込み中...</p>
          </section>
        ) : null}

        {!isLoading && !loadError && !notFound && movie ? (
          <>
            <CatalogEditorHeader
              title={isCreateMode ? '映画を登録' : '映画を編集'}
              listPath="/movies"
              listLabel="映画"
              entity={!isCreateMode && movieId !== null ? { name: movie.title, path: `/movies/${movieId}` } : undefined}
            />

            <div className="catalog-editor-grid">
              <div className="catalog-editor-stack">
                {/* 基本情報 */}
                <section className="theater-panel catalog-editor-stack">
                  <h2>基本情報</h2>
                  <div className="catalog-editor-fields">
                    <div className="catalog-editor-field">
                      <label htmlFor="movie-edit-title">
                        邦題
                      </label>
                      <input
                        id="movie-edit-title"
                        aria-invalid={Boolean(titleError)}
                        aria-describedby={titleError ? "movie-edit-title-error" : undefined}
                        type="text"
                        className={titleError ? 'catalog-editor-invalid' : ''}
                        value={title}
                        onChange={(e) => {
                          setTitle(e.target.value)
                          if (titleError) setTitleError(null)
                        }}
                      />
                      {titleError ? (
                        <span id="movie-edit-title-error" className="catalog-editor-field-error" role="alert">{titleError}</span>
                      ) : null}
                    </div>

                    <div className="catalog-editor-field">
                      <label htmlFor="movie-edit-original-title">原題</label>
                      <input
                        id="movie-edit-original-title"
                        type="text"
                        value={originalTitle}
                        onChange={(e) => setOriginalTitle(e.target.value)}
                      />
                    </div>

                    <div className="catalog-editor-field">
                      <label htmlFor="movie-edit-release-year">制作年</label>
                      <input
                        id="movie-edit-release-year"
                        type="number"
                        value={releaseYear}
                        onChange={(e) => setReleaseYear(e.target.value)}
                      />
                    </div>

                    <div className="catalog-editor-field">
                      <label htmlFor="movie-edit-runtime">上映時間（分）</label>
                      <div className="movie-edit-runtime-wrap">
                        <input
                          id="movie-edit-runtime"
                          aria-invalid={Boolean(runtimeError)}
                          aria-describedby={runtimeError ? "movie-edit-runtime-error" : undefined}
                          type="number"
                          min={0}
                          className={runtimeError ? 'catalog-editor-invalid' : ''}
                          value={runtime}
                          onChange={(e) => {
                            setRuntime(e.target.value)
                            if (runtimeError) setRuntimeError(null)
                          }}
                        />
                          </div>
                      {runtimeError ? (
                        <span id="movie-edit-runtime-error" className="catalog-editor-field-error" role="alert">{runtimeError}</span>
                      ) : null}
                    </div>

                    <TagField
                      id="movie-edit-countries"
                      label="制作国"
                      chips={countryChips}
                      inputValue={countryInput}
                      placeholder="制作国を検索"
                      suggestions={countrySuggestions}
                      onInputChange={setCountryInput}
                      onSelectSuggestion={addCountry}
                      onRemoveChip={(code) =>
                        setCountries((prev) => prev.filter((existing) => existing !== code))
                      }
                      onCommitFreeText={commitCountryFreeText}
                    />

                    <TagField
                      id="movie-edit-languages"
                      label="使用言語"
                      chips={languageChips}
                      inputValue={languageInput}
                      placeholder="言語を検索"
                      suggestions={languageSuggestions}
                      onInputChange={setLanguageInput}
                      onSelectSuggestion={addLanguage}
                      onRemoveChip={(code) =>
                        setLanguages((prev) => prev.filter((existing) => existing !== code))
                      }
                      onCommitFreeText={commitLanguageFreeText}
                    />

                    <TagField
                      id="movie-edit-genres"
                      label="ジャンル"
                      chips={genreChips}
                      inputValue={genreInput}
                      placeholder="ジャンル名で検索"
                      suggestions={genreSuggestions}
                      onInputChange={setGenreInput}
                      onSelectSuggestion={addGenre}
                      onRemoveChip={(name) =>
                        setGenreNames((prev) => prev.filter((existing) => existing !== name))
                      }
                      onCommitFreeText={() => addGenre(genreInput)}
                    />

                    <TagField
                      id="movie-edit-series"
                      label="シリーズ"
                      chips={seriesChips}
                      inputValue={seriesInput}
                      placeholder="シリーズ名で検索"
                      suggestions={seriesSuggestions}
                      onInputChange={setSeriesInput}
                      onSelectSuggestion={addSeries}
                      onRemoveChip={(key) =>
                        setSeriesItems((prev) =>
                          prev.filter((series) => String(series.id) !== key),
                        )
                      }
                    />

                    <div className="catalog-editor-full catalog-editor-field">
                      <TagField
                        id="movie-edit-tags"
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
                          映画タグが登録されていません。タグ管理ページから追加してください。
                        </span>
                      ) : null}
                    </div>
                  </div>
                </section>

                {/* あらすじ */}
                <section className="theater-panel catalog-editor-stack">
                  <h2>あらすじ</h2>
                  <textarea
                    aria-label="作品紹介"
                    rows={4}
                    value={overview}
                    onChange={(e) => setOverview(e.target.value)}
                  />
                </section>

                <section className="theater-panel catalog-editor-stack">
                  <header className="catalog-editor-row">
                    <h2>キャスト・スタッフ</h2>
                    <button
                      type="button"
                      className="theater-button"
                      onClick={() => setCreditDialog({
                        mode: 'add',
                        roleType: 'cast',
                        person: null,
                        positionRole: '',
                        characterName: '',
                      })}
                    >
                      クレジットを追加
                    </button>
                  </header>
                  {creditError ? <p className="catalog-editor-field-error" role="alert">{creditError}</p> : null}
                  {credits.length === 0 ? (
                    <p className="catalog-editor-empty">クレジットは未登録です。</p>
                  ) : (
                    <div className="catalog-editor-table-scroll" tabIndex={0} role="region" aria-label="キャスト・スタッフ">
                      <table className="catalog-editor-table">
                        <thead>
                          <tr><th scope="col">区分</th><th scope="col">人物</th><th scope="col">役職・役名</th><th scope="col">操作</th></tr>
                        </thead>
                        <tbody>
                          {credits.map(({ person, roleType, role, characterName }) => (
                            <tr key={`${person.id}-${role}`}>
                              <td>{roleType === 'cast' ? 'キャスト' : 'スタッフ'}</td>
                              <td>
                                <Link className="theater-section-link" to={`/persons/${person.id}`}>
                                  {person.name}
                                </Link>
                              </td>
                              <td>{roleType === 'cast' ? characterName || '—' : creditRoleToLabel(role)}</td>
                              <td>
                                <div className="catalog-editor-button-row">
                                  <button
                                    type="button"
                                    className="theater-icon-button"
                                    aria-label={`${person.name} を編集`}
                                    onClick={() => setCreditDialog({
                                      mode: 'edit',
                                      roleType,
                                      person,
                                      positionRole: roleType === 'staff' ? role : '',
                                      characterName,
                                      editingPersonId: person.id,
                                      editingRole: role,
                                    })}
                                  >
                                    <span className="material-symbols-outlined" aria-hidden="true">edit</span>
                                  </button>
                                  <button
                                    type="button"
                                    className="theater-icon-button catalog-editor-danger-button"
                                    aria-label={`${person.name} を削除`}
                                    onClick={() => void handleDeleteCredit(person.id, role)}
                                  >
                                    <span className="material-symbols-outlined" aria-hidden="true">delete</span>
                                  </button>
                                </div>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </section>

                {/* 外部メタデータ */}
                <section className="theater-panel catalog-editor-stack">
                  <h2>外部メタデータ</h2>

                  {externalError ? (
                    <p className="catalog-editor-field-error" role="alert">
                      {externalError}
                    </p>
                  ) : null}

                  <div className="movie-edit-external-list">
                    {movie.externalIds.length === 0 ? (
                      <p className="catalog-editor-empty">外部メタデータは登録されていません。</p>
                    ) : null}
                    {movie.externalIds.map((external) => (
                      <div key={external.id} className="movie-edit-external-item">
                        <div>
                          <span className="movie-edit-external-provider">
                            {externalProviderKeyToLabel(external.provider)}
                          </span>
                          <span className="movie-edit-external-id">{external.externalId}</span>
                        </div>
                        <button
                          type="button"
                          className="theater-icon-button catalog-editor-danger-button"
                          aria-label={`${externalProviderKeyToLabel(external.provider)} の外部IDを削除`}
                          onClick={() => void handleDeleteExternalId(external.id)}
                        >
                          <span className="material-symbols-outlined">delete</span>
                        </button>
                      </div>
                    ))}
                  </div>

                  <div className="movie-edit-external-form">
                    <div className="movie-edit-external-inputs">
                      <select
                        aria-label="サービス種別"
                        value={externalProvider}
                        onChange={(e) => {
                          setExternalProvider(e.target.value)
                          if (externalError) setExternalError(null)
                        }}
                      >
                        {EXTERNAL_PROVIDER_OPTIONS.map((option) => (
                          <option key={option.value} value={option.value}>
                            {option.label}
                          </option>
                        ))}
                      </select>
                      <input
                        type="text"
                        placeholder="サービスでの作品ID"
                        aria-label="外部サービスID"
                        value={externalIdInput}
                        onChange={(e) => {
                          setExternalIdInput(e.target.value)
                          if (externalError) setExternalError(null)
                        }}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') void handleAddExternalId()
                        }}
                      />
                    </div>
                    <button
                      type="button"
                      className="theater-button"
                      onClick={() => void handleAddExternalId()}
                      disabled={isAddingExternalId}
                    >
                      <span className="material-symbols-outlined">add</span>
                      {isAddingExternalId ? '追加中...' : '外部IDを追加'}
                    </button>
                  </div>
                </section>
              </div>
              <div className="catalog-editor-stack">
                {/* メディアギャラリー */}
                <section className="theater-panel catalog-editor-stack">
                  <h2>画像ギャラリー</h2>
                  {galleryError ? (
                    <p
                      className="catalog-editor-field-error movie-edit-gallery-error"
                      role="alert"
                    >
                      {galleryError}
                    </p>
                  ) : null}

                  {images.length === 0 && uploadingFileNames.length === 0 ? (
                    <p className="catalog-editor-empty">画像が登録されていません。</p>
                  ) : (
                    <div className="movie-edit-gallery-images">
                      {images.map((image) => (
                        <div
                          key={image.id}
                          className="movie-edit-gallery-item"
                        >
                          <ProcessingImage imageId={image.id} processingStatus={image.processingStatus} processingError={image.processingError} src={image.url} alt={image.altText} onError={handleImageError} />
                          {deletingImageIds.has(image.id) ? (
                            <div className="movie-edit-gallery-item-overlay">削除中...</div>
                          ) : (
                            <>
                              <button
                                type="button"
                                className="theater-icon-button catalog-editor-danger-button"
                                aria-label="画像を削除"
                                disabled={isGalleryLocked}
                                onClick={() => void handleDeleteImage(image.id)}
                              >
                                <span className="material-symbols-outlined">close</span>
                              </button>
                              <div className="movie-edit-gallery-item-type">
                                <select
                                  aria-label="画像種別"
                                  value={IMAGE_TYPE_OPTIONS.find((option) => option.value === image.description?.trim().toLowerCase())?.value ?? ''}
                                  disabled={isGalleryLocked || updatingImageTypeIds.has(image.id)}
                                  onChange={(e) =>
                                    void handleImageTypeChange(image.id, e.target.value)
                                  }
                                >
                                  {IMAGE_TYPE_OPTIONS.map((option) => (
                                    <option key={option.value} value={option.value}>
                                      {option.label}
                                    </option>
                                  ))}
                                </select>
                              </div>
                            </>
                          )}
                        </div>
                      ))}
                      {uploadingFileNames.map((fileName, index) => (
                        <div
                          key={`${fileName}-${index}`}
                          className="movie-edit-gallery-item movie-edit-gallery-item--uploading"
                        >
                          <div className="movie-edit-gallery-item-overlay">
                            アップロード中...
                          </div>
                        </div>
                      ))}
                    </div>
                  )}

                  <div className="catalog-editor-field">
                    <label htmlFor="movie-edit-gallery-url">画像のURL</label>
                    <div className="movie-edit-gallery-url-row">
                      <input
                        id="movie-edit-gallery-url"
                        type="url"
                        placeholder="https://…"
                        value={imageUrlInput}
                        onChange={(e) => changeImageUrl(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') void handleAddImageUrl()
                        }}
                        disabled={isGalleryLocked || isAddingImageUrl}
                      />
                      <select
                        aria-label="登録する画像の種別"
                        value={urlImageType}
                        onChange={(e) => setUrlImageType(e.target.value)}
                        disabled={isGalleryLocked || isAddingImageUrl}
                      >
                        {IMAGE_TYPE_OPTIONS.map((option) => (
                          <option key={option.value} value={option.value}>
                            {option.label}
                          </option>
                        ))}
                      </select>
                      <button
                        type="button"
                        className="theater-button"
                        onClick={() => void handleAddImageUrl()}
                        disabled={isGalleryLocked || isAddingImageUrl}
                      >
                        {isAddingImageUrl ? '追加中...' : 'URLから画像を追加'}
                      </button>
                    </div>
                  </div>
                  <div className="catalog-editor-field">
                    <div className="catalog-editor-field">
                      <label htmlFor="movie-edit-gallery-file">画像ファイル</label>
                      <select
                        aria-label="アップロードする画像の種別"
                        value={uploadImageType}
                        disabled={isGalleryLocked}
                        onChange={(e) => setUploadImageType(e.target.value)}
                      >
                        {IMAGE_TYPE_OPTIONS.map((option) => (
                          <option key={option.value} value={option.value}>
                            {option.label}
                          </option>
                        ))}
                      </select>
                    </div>
                    <input
                      ref={imageFileInputRef}
                      id="movie-edit-gallery-file"
                      type="file"
                      accept={IMAGE_ACCEPT}
                      disabled={isGalleryLocked}
                      multiple
                      className="movie-edit-gallery-file-input"
                      onChange={handleImageFileChange}
                    />
                    <button
                      type="button"
                      className={`movie-edit-gallery-dropzone${isDraggingOver ? ' movie-edit-gallery-dropzone--active' : ''}`}
                      disabled={isGalleryLocked}
                      onClick={() => imageFileInputRef.current?.click()}
                      onDragOver={(e) => {
                        e.preventDefault()
                        if (!isGalleryLocked) setIsDraggingOver(true)
                      }}
                      onDragLeave={() => setIsDraggingOver(false)}
                      onDrop={handleImageDrop}
                    >
                      <span className="material-symbols-outlined" aria-hidden="true">cloud_upload</span>
                      <span>ファイルを選択、またはここにドロップ</span>
                      <span className="movie-edit-gallery-dropzone-note">
                        JPG、PNG、BMP、WebP（最大10MB）
                      </span>
                    </button>
                  </div>

                </section>

                {/* 危険な操作（新規登録モードでは削除対象がないため表示しない） */}
                {isCreateMode ? null : (
                  <section className="theater-panel catalog-editor-stack catalog-editor-danger">
                    <h2>映画を削除</h2>
                    <div className="movie-edit-danger-body">
                      <div className="movie-edit-danger-text">
                        <p>
                          映画とそれに紐づくクレジット・外部ID・画像がすべて削除されます。この操作は取り消せません。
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
                        <span className="material-symbols-outlined">delete</span>
                        {isDeleting ? '削除中...' : '削除の確認'}
                      </button>
                    </div>
                  </section>
                )}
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
                {isCreateMode
                  ? isSaving
                    ? '登録中...'
                    : '映画を登録'
                  : isSaving
                    ? '保存中...'
                    : '変更を保存'}
              </button>
            </div>
          </>
        ) : null}
      </main>

      <Footer />

      {creditDialog ? (
        <CastStaffDialog
          mode={creditDialog.mode}
          initialRoleType={creditDialog.roleType}
          initialPerson={creditDialog.person}
          initialPositionRole={creditDialog.positionRole}
          initialCharacterName={creditDialog.characterName}
          onCancel={() => setCreditDialog(null)}
          onSubmit={handleCreditDialogSubmit}
        />
      ) : null}
    </div>
  )
}
