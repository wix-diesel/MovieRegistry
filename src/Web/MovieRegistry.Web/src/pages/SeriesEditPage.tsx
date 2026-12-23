import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useBlocker, useNavigate, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { useDocumentDraft } from '../auth/documentAccess'
import { Footer } from '../components/main/Footer'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { CatalogEditorHeader } from '../components/catalog-edit/CatalogEditorHeader'
import { MoviePoster } from '../components/main/MoviePoster'
import { SeriesImageField } from '../components/series-edit/SeriesImageField'
import { SeriesMovieSelectDialog } from '../components/series-edit/SeriesMovieSelectDialog'
import { buildPageTitle } from '../config/appConfig'
import type { MovieCardItem, MovieListItem } from '../models/movie'
import type { SeriesImageType } from '../models/series'
import { buildPageNumberWindow } from '../services/paginationService'
import {
  addMovieToSeries,
  createSeries,
  getSeriesDetail,
  removeMovieFromSeries,
  saveSeriesMovieOrder,
  updateSeries,
  uploadSeriesImage,
} from '../services/seriesService'
import { validateImageFile } from '../constants/image'
import '../styles/collection.css'
import '../styles/catalog-editor.css'

interface SeriesEditPageProps {
  mode?: 'create' | 'edit'
}

// 収録作品テーブルの 1 ページあたり表示件数
const MOVIE_PAGE_SIZE = 10

const IMAGE_FIELDS: { type: SeriesImageType; label: string }[] = [
  { type: 'poster', label: 'ポスター' },
  { type: 'backdrop', label: '背景画像' },
]

// 保存待ちの画像（アップロードはシリーズ保存時にまとめて行う）
interface PendingImage {
  file: File
  previewUrl: string
}

type ImageSlots<T> = Record<SeriesImageType, T>

const emptySlots = <T,>(value: T): ImageSlots<T> => ({ poster: value, backdrop: value })

/**
 * シリーズの新規作成・編集ページ。
 */
export const SeriesEditPage = ({ mode = 'edit' }: SeriesEditPageProps) => {
  const { id } = useParams()
  const { accountName, logout } = useAuth()
  const navigate = useNavigate()
  const [searchText, setSearchText] = useState('')

  const isCreateMode = mode === 'create'

  const [isLoading, setIsLoading] = useState(!isCreateMode)
  const [loadError, setLoadError] = useState<string | null>(null)

  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [imageUrls, setImageUrls] = useState<ImageSlots<string | null>>(emptySlots(null))
  const [movies, setMovies] = useState<MovieCardItem[]>([])
  const [imageUrlEdits, setImageUrlEdits] = useState<ImageSlots<string>>(emptySlots(''))
  const [movieCount, setMovieCount] = useState(0)
  const [currentPage, setCurrentPage] = useState(1)

  // 保存済みの値。未保存判定に使用する
  const [savedName, setSavedName] = useState('')
  const [savedDescription, setSavedDescription] = useState('')

  const [pendingImages, setPendingImages] = useState<ImageSlots<PendingImage | null>>(
    emptySlots(null),
  )
  const [imageErrors, setImageErrors] = useState<ImageSlots<string | null>>(emptySlots(null))

  const [nameError, setNameError] = useState<string | null>(null)
  const [saveError, setSaveError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)

  const [isDialogOpen, setIsDialogOpen] = useState(false)
  const [movieActionError, setMovieActionError] = useState<string | null>(null)
  const [isOrderingMovies, setIsOrderingMovies] = useState(false)
  const [removingMovieId, setRemovingMovieId] = useState<number | null>(null)

  // 保存完了後にナビゲーションガードを通過させるためのフラグ
  const bypassGuardRef = useRef(false)
  // 解放漏れを防ぐため、生成したプレビュー用オブジェクト URL を保持する
  const objectUrlsRef = useRef<string[]>([])

  const seriesId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  const hasPendingImages = IMAGE_FIELDS.some((field) => pendingImages[field.type] !== null)
  const hasUnsavedChanges =
    name !== savedName || description !== savedDescription || hasPendingImages ||
    IMAGE_FIELDS.some(({ type }) => imageUrlEdits[type] !== '') || (isCreateMode && movies.length > 0)
  useDocumentDraft(hasUnsavedChanges)

  // ブラウザバック・リロード時の未保存ガード
  useEffect(() => {
    if (!hasUnsavedChanges) return

    const handler = (e: BeforeUnloadEvent) => {
      e.preventDefault()
      e.returnValue = ''
    }
    window.addEventListener('beforeunload', handler)
    return () => window.removeEventListener('beforeunload', handler)
  }, [hasUnsavedChanges])

  // React Router のナビゲーションガード
  const blocker = useBlocker(() => hasUnsavedChanges && !bypassGuardRef.current)

  useEffect(() => {
    if (blocker.state === 'blocked') {
      if (window.confirm('変更を破棄しますか？')) {
        blocker.proceed()
      } else {
        blocker.reset()
      }
    }
  }, [blocker])

  // プレビュー用のオブジェクト URL をアンマウント時に解放する
  useEffect(
    () => () => {
      objectUrlsRef.current.forEach((url) => URL.revokeObjectURL(url))
      objectUrlsRef.current = []
    },
    [],
  )

  const loadData = useCallback(async () => {
    if (isCreateMode) {
      setIsLoading(false)
      return
    }

    if (seriesId === null) {
      setLoadError('シリーズ ID が不正です。')
      setIsLoading(false)
      return
    }

    setIsLoading(true)
    setLoadError(null)

    try {
      const response = await getSeriesDetail(seriesId, true)
      setName(response.series.name)
      setSavedName(response.series.name)
      setDescription(response.series.description ?? '')
      setSavedDescription(response.series.description ?? '')
      setImageUrls({
        poster: response.series.posterUrl,
        backdrop: response.series.backdropUrl,
      })
      setMovies(response.movies)
      setMovieCount(response.series.movieCount)
    } catch (error) {
      setLoadError(
        error instanceof Error ? error.message : 'シリーズ情報の取得に失敗しました。',
      )
    } finally {
      setIsLoading(false)
    }
  }, [isCreateMode, seriesId])

  useEffect(() => {
    const timerId = window.setTimeout(() => {
      void loadData()
    }, 0)
    return () => window.clearTimeout(timerId)
  }, [loadData])

  useEffect(() => {
    document.title = buildPageTitle(isCreateMode ? 'シリーズを登録' : 'シリーズを編集')
  }, [isCreateMode])

  // シリーズに属する映画を取得し直す
  const reloadMovies = useCallback(async (targetSeriesId: number) => {
    const response = await getSeriesDetail(targetSeriesId, true)
    setMovies(response.movies)
    setMovieCount(response.series.movieCount)
  }, [])

  const handleSelectImage = (imageType: SeriesImageType, file: File) => {
    const validationError = validateImageFile(file)
    if (validationError) {
      setImageErrors((prev) => ({ ...prev, [imageType]: validationError }))
      return
    }

    setImageUrlEdits((previous) => ({ ...previous, [imageType]: '' }))
    const previewUrl = URL.createObjectURL(file)
    objectUrlsRef.current.push(previewUrl)

    setPendingImages((prev) => {
      const previous = prev[imageType]
      if (previous) {
        URL.revokeObjectURL(previous.previewUrl)
        objectUrlsRef.current = objectUrlsRef.current.filter(
          (url) => url !== previous.previewUrl,
        )
      }
      return { ...prev, [imageType]: { file, previewUrl } }
    })
    setImageErrors((prev) => ({ ...prev, [imageType]: null }))
  }

  const handleClearImage = (imageType: SeriesImageType) => {
    setPendingImages((prev) => {
      const previous = prev[imageType]
      if (previous) {
        URL.revokeObjectURL(previous.previewUrl)
        objectUrlsRef.current = objectUrlsRef.current.filter(
          (url) => url !== previous.previewUrl,
        )
      }
      return { ...prev, [imageType]: null }
    })
    setImageErrors((prev) => ({ ...prev, [imageType]: null }))
  }

  // 保存待ち画像を順にアップロードし、失敗した画像種別のラベルを返す
  const uploadPendingImages = async (targetSeriesId: number): Promise<string[]> => {
    const failedLabels: string[] = []

    for (const field of IMAGE_FIELDS) {
      const pending = pendingImages[field.type]
      if (!pending) continue

      try {
        const updated = await uploadSeriesImage(targetSeriesId, pending.file, field.type)
        // 続けて保存された場合に古い URL を送り返さないよう最新値へ差し替える
        setImageUrls({ poster: updated.posterUrl, backdrop: updated.backdropUrl })
        handleClearImage(field.type)
      } catch (error) {
        failedLabels.push(field.label)
        setImageErrors((prev) => ({
          ...prev,
          [field.type]:
            error instanceof Error ? error.message : '画像の登録に失敗しました。',
        }))
      }
    }

    return failedLabels
  }

  const handleSave = async () => {
    if (name.trim().length === 0) {
      setNameError('シリーズ名は必須です。')
      document.getElementById('series-name')?.focus()
      return
    }

    setNameError(null)
    setSaveError(null)
    const nextUrls = { ...imageUrls }
    const urlErrors = emptySlots<string | null>(null)
    for (const { type } of IMAGE_FIELDS) {
      const url = imageUrlEdits[type].trim()
      if (!url || pendingImages[type]) continue
      try {
        if (!['http:', 'https:'].includes(new URL(url).protocol)) throw new TypeError()
        nextUrls[type] = url
      } catch {
        urlErrors[type] = 'HTTP または HTTPS の画像URLを入力してください。'
      }
    }
    setImageErrors(urlErrors)
    if (Object.values(urlErrors).some(Boolean)) {
      setSaveError('画像URLを確認してください。')
      return
    }
    setIsSaving(true)

    try {
      const input = {
        name: name.trim(),
        description: description.trim() || null,
        posterUrl: nextUrls.poster,
        backdropUrl: nextUrls.backdrop,
      }

      const saved = isCreateMode
        ? await createSeries({ ...input, movieIds: movies.map(({ id }) => id) })
        : seriesId !== null
          ? await updateSeries(seriesId, input)
          : null

      if (saved === null) {
        setSaveError('シリーズ ID が不正です。')
        return
      }

      setSavedName(input.name)
      setSavedDescription(input.description ?? '')
      setImageUrls({ poster: saved.posterUrl, backdrop: saved.backdropUrl })
      setImageUrlEdits(emptySlots(''))

      // 画像はシリーズ作成後にしか登録できないため、保存完了後にアップロードする
      const failedLabels = await uploadPendingImages(saved.id)

      if (failedLabels.length > 0) {
        setSaveError(
          `シリーズを保存しましたが、${failedLabels.join(' / ')} を登録できませんでした。画像を選び直してください。`,
        )
        if (isCreateMode) {
          // 作成済みのシリーズを編集し続けられるように編集ページへ遷移する
          bypassGuardRef.current = true
          navigate(`/series/${saved.id}/edit`, { replace: true })
        }
        return
      }

      bypassGuardRef.current = true
      navigate(`/series/${saved.id}`)
    } catch (error) {
      setSaveError(
        error instanceof Error ? error.message : '保存に失敗しました。再度お試しください。',
      )
    } finally {
      setIsSaving(false)
    }
  }

  const handleCancel = () => {
    if (!isCreateMode && seriesId !== null) {
      navigate(`/series/${seriesId}`)
      return
    }

    navigate('/series')
  }

  const handleAddMovies = async (selectedMovies: MovieListItem[]) => {
    if (isCreateMode) {
      setMovies((previous) => [...previous, ...selectedMovies.map((movie) => ({
        id: movie.id,
        title: movie.title,
        posterUrl: movie.thumbnailUrl,
        releasedYear: Number(movie.releasedYearDisplay) || null,
        runtime: Number.parseInt(movie.runtimeDisplay, 10) || null,
        isOwned: movie.owned,
      }))])
      setIsDialogOpen(false)
      return
    }

    if (seriesId === null) return

    setMovieActionError(null)

    // 映画ごとに独立した更新のため並列実行する。
    // 一部だけ失敗しても成功分は反映されるよう allSettled で受け止める。
    const results = await Promise.allSettled(
      selectedMovies.map(({ id }) => addMovieToSeries(seriesId, id)),
    )
    await reloadMovies(seriesId)

    const failedCount = results.filter((result) => result.status === 'rejected').length
    if (failedCount > 0) {
      throw new Error(`${failedCount} 件の映画を追加できませんでした。`)
    }

    setIsDialogOpen(false)
  }

  const handleRemoveMovie = async (movie: MovieCardItem) => {
    if (isCreateMode) {
      setMovies((previous) => previous.filter(({ id }) => id !== movie.id))
      return
    }
    if (seriesId === null) return

    const confirmed = window.confirm(
      `「${movie.title}」をこのシリーズから外します。よろしいですか？`,
    )
    if (!confirmed) return

    setMovieActionError(null)
    setRemovingMovieId(movie.id)

    try {
      await removeMovieFromSeries(seriesId, movie.id)
      await reloadMovies(seriesId)
    } catch (error) {
      setMovieActionError(
        error instanceof Error ? error.message : 'シリーズからの解除に失敗しました。',
      )
    } finally {
      setRemovingMovieId(null)
    }
  }

  const handleMoveMovie = async (from: number, to: number) => {
    if (from === to || to < 0 || to >= movies.length) return
    const next = [...movies]
    const [movie] = next.splice(from, 1)
    next.splice(to, 0, movie)
    setMovieActionError(null)

    if (!isCreateMode && seriesId !== null) {
      setIsOrderingMovies(true)
      try {
        await saveSeriesMovieOrder(seriesId, next.map(({ id }) => id))
      } catch (error) {
        setMovieActionError(error instanceof Error ? error.message : '並び順を保存できませんでした。')
        return
      } finally {
        setIsOrderingMovies(false)
      }
    }

    setMovies(next)
    setCurrentPage(Math.floor(to / MOVIE_PAGE_SIZE) + 1)
  }

  const movieActionsDisabled = isSaving || isOrderingMovies || removingMovieId !== null
  const canReorder = isCreateMode || movies.length === movieCount
  const showingCount = isCreateMode ? movies.length : movieCount

  // ページ番号は描画時に丸めるため、作品の増減後も追加の状態更新を必要としない
  const totalPages = movies.length > 0 ? Math.ceil(movies.length / MOVIE_PAGE_SIZE) : 0
  const safePage = totalPages > 0 ? Math.min(Math.max(currentPage, 1), totalPages) : 1
  const pageStartIndex = (safePage - 1) * MOVIE_PAGE_SIZE
  const displayedMovies = movies.slice(pageStartIndex, pageStartIndex + MOVIE_PAGE_SIZE)
  const pageNumberWindow = buildPageNumberWindow(safePage, totalPages, 5)
  const showingStart = movies.length > 0 ? pageStartIndex + 1 : 0
  const showingEnd = pageStartIndex + displayedMovies.length

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar
        activeKey="series"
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
            <p>シリーズ情報を読み込み中...</p>
          </section>
        ) : null}

        {!isLoading && !loadError ? (
          <>
            <CatalogEditorHeader
              title={isCreateMode ? 'シリーズを登録' : 'シリーズを編集'}
              listPath="/series"
              listLabel="シリーズ"
              entity={!isCreateMode && seriesId !== null ? { name: savedName, path: `/series/${seriesId}` } : undefined}
            />

            <div className="catalog-editor-grid">
              <div className="catalog-editor-stack">
                <section className="theater-panel catalog-editor-stack">
                  <h2>基本情報</h2>
                  <div className="catalog-editor-field">
                    <label htmlFor="series-name">シリーズ名</label>
                    <input
                      id="series-name"
                      aria-invalid={Boolean(nameError)}
                      aria-describedby={nameError ? 'series-name-error' : undefined}
                      value={name}
                      onChange={(event) => {
                        setName(event.target.value)
                        if (nameError) setNameError(null)
                      }}
                    />
                    {nameError ? <span id="series-name-error" className="catalog-editor-field-error" role="alert">{nameError}</span> : null}
                  </div>
                  <div className="catalog-editor-field">
                    <label htmlFor="series-description">説明</label>
                    <textarea id="series-description" rows={5} value={description} onChange={(event) => setDescription(event.target.value)} />
                  </div>
                </section>

                <section className="theater-panel catalog-editor-stack">
                  <header className="catalog-editor-row">
                    <h2>作品の並び順</h2>
                    <button type="button" className="theater-button" onClick={() => setIsDialogOpen(true)} disabled={movieActionsDisabled}>
                      映画を追加
                    </button>
                  </header>

                  {movieActionError ? <p className="catalog-editor-field-error" role="alert">{movieActionError}</p> : null}
                  {isOrderingMovies ? <p className="catalog-editor-help" role="status">並び順を保存中...</p> : null}
                  {!canReorder ? <p className="catalog-editor-help">収録作品が変更されました。再読み込みしてから並べ替えてください。</p> : null}

                  {movies.length === 0 ? (
                    <p className="catalog-editor-empty">このシリーズにはまだ映画が登録されていません</p>
                  ) : (
                    <>
                      <div className="catalog-editor-table-scroll" tabIndex={0} role="region" aria-label="シリーズ作品の並び順">
                        <table className="catalog-editor-table">
                          <thead>
                            <tr>
                              <th scope="col">順番</th>
                              <th scope="col">映画</th>
                              <th scope="col">制作年</th>
                              <th scope="col">操作</th>
                            </tr>
                          </thead>
                          <tbody>
                            {displayedMovies.map((movie, index) => {
                              const position = pageStartIndex + index
                              return (
                                <tr key={movie.id}>
                                  <td>
                                    <select
                                      className="series-edit-position"
                                      aria-label={`${movie.title} の順番`}
                                      value={position}
                                      disabled={movieActionsDisabled || !canReorder}
                                      onChange={(event) => void handleMoveMovie(position, Number(event.target.value))}
                                    >
                                      {movies.map(({ id }, order) => <option key={id} value={order}>{order + 1}</option>)}
                                    </select>
                                  </td>
                                  <td>
                                    <div className="series-edit-film">
                                      <MoviePoster imageUrl={movie.posterUrl} className="series-edit-film-poster" />
                                      <div>
                                        <span className="text-clamp-2" title={movie.title}>{movie.title}</span>
                                        {movie.runtime ? <p className="catalog-editor-help">{movie.runtime} 分</p> : null}
                                      </div>
                                    </div>
                                  </td>
                                  <td>{movie.releasedYear ?? '—'}</td>
                                  <td>
                                    <div className="catalog-editor-button-row">
                                      <button
                                        type="button"
                                        className="theater-icon-button"
                                        onClick={() => navigate(`/movies/${movie.id}/edit`)}
                                        aria-label={`${movie.title} を編集`}
                                      >
                                        <span className="material-symbols-outlined" aria-hidden="true">edit</span>
                                      </button>
                                      <button
                                        type="button"
                                        className="theater-icon-button catalog-editor-danger-button"
                                        onClick={() => void handleRemoveMovie(movie)}
                                        disabled={movieActionsDisabled}
                                        aria-label={`${movie.title} をシリーズから外す`}
                                      >
                                        <span className="material-symbols-outlined" aria-hidden="true">remove_circle</span>
                                      </button>
                                    </div>
                                  </td>
                                </tr>
                              )
                            })}
                          </tbody>
                        </table>
                      </div>

                      <p className="catalog-editor-help">{showingCount}作品中 {showingStart}–{showingEnd}作品を表示</p>
                    </>
                  )}

                  {totalPages > 1 ? (
                    <nav className="catalog-editor-button-row" aria-label="収録作品のページ">
                      <button
                        type="button"
                        className="theater-icon-button"
                        onClick={() => setCurrentPage(safePage - 1)}
                        disabled={safePage <= 1}
                        aria-label="前のページ"
                      >
                        <span className="material-symbols-outlined" aria-hidden="true">chevron_left</span>
                      </button>
                      {pageNumberWindow.map((pageNumber) => (
                        <button
                          type="button"
                          className="theater-button"
                          key={pageNumber}
                          onClick={() => setCurrentPage(pageNumber)}
                          aria-current={pageNumber === safePage ? 'page' : undefined}
                        >
                          {pageNumber}
                        </button>
                      ))}
                      <button
                        type="button"
                        className="theater-icon-button"
                        onClick={() => setCurrentPage(safePage + 1)}
                        disabled={safePage >= totalPages}
                        aria-label="次のページ"
                      >
                        <span className="material-symbols-outlined" aria-hidden="true">chevron_right</span>
                      </button>
                    </nav>
                  ) : null}
                </section>
              </div>

              <section className="theater-panel catalog-editor-stack">
                <h2>画像</h2>
                {IMAGE_FIELDS.map(({ type, label }) => (
                  <SeriesImageField
                    key={type}
                    imageType={type}
                    label={label}
                    currentUrl={imageUrls[type]}
                    urlInput={imageUrlEdits[type]}
                    pendingPreviewUrl={pendingImages[type]?.previewUrl ?? null}
                    error={imageErrors[type]}
                    disabled={isSaving}
                    onUrlChange={(value) => {
                      handleClearImage(type)
                      setImageUrlEdits((previous) => ({ ...previous, [type]: value }))
                    }}
                    onSelect={(file) => handleSelectImage(type, file)}
                    onClear={() => handleClearImage(type)}
                  />
                ))}
                {hasPendingImages ? <p className="catalog-editor-help" role="status">選択した画像は保存時に登録されます。</p> : null}
              </section>
            </div>

            {saveError ? (
              <div className="theater-panel catalog-editor-save-error" role="alert">
                <p>{saveError}</p>
              </div>
            ) : null}

            <div className="catalog-editor-actions">
              {hasUnsavedChanges ? <span className="catalog-editor-help" role="status">未保存の変更があります</span> : null}
              <button type="button" className="theater-button" onClick={handleCancel} disabled={isSaving}>キャンセル</button>
              <button type="button" className="theater-button theater-button-primary" onClick={() => void handleSave()} disabled={movieActionsDisabled}>
                {isSaving ? '保存中...' : isCreateMode ? 'シリーズを登録' : '変更を保存'}
              </button>
            </div>
          </>
        ) : null}
      </main>

      {isDialogOpen ? (
        <SeriesMovieSelectDialog
          registeredMovieIds={movies.map((movie) => movie.id)}
          onCancel={() => setIsDialogOpen(false)}
          onSubmit={handleAddMovies}
        />
      ) : null}

      <Footer />
    </div>
  )
}
