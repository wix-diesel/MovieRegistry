import { ProcessingImage } from '../components/common/ProcessingImage'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { WRITER_ROLES, hasAnyRole } from '../auth/roles'
import { useMovieWishlist } from '../hooks/useMovieWishlist'
import { TileScroller } from '../components/common/TileScroller'
import { ExternalLinkList } from '../components/main/ExternalLinkList'
import { Footer } from '../components/main/Footer'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { PersonCard } from '../components/main/PersonCard'
import { FriendOwners, MovieSharingPanel } from '../components/movie-detail/MovieSharingPanel'
import { friendsEnabled } from '../config/friends'
import { MovieViewingOptions } from '../components/movie-detail/MovieViewingOptions'
import { buildPageTitle } from '../config/appConfig'
import {
  countryCodeToJapaneseLabel,
  languageCodeToJapaneseLabel,
} from '../constants/localization'
import type { MovieDetail, MovieImage, MovieStaffMember } from '../models/movie'
import {
  deleteMovieMemo,
  deleteMovieOwnership,
  deleteMyMovieReview,
  getMovieCoreDetail,
  getMovieExternalReviewScores,
  getMovieMemo,
  getMovieOwnership,
  getMovieWatchProviders,
  getMyMovieReview,
  saveMovieMemo,
  upsertMovieOwnership,
  upsertMyMovieReview,
} from '../services/movieService'
import { handleImageError } from '../constants/image'
import { byMovieImageIdAscending, getMovieBackdropImages } from '../utils/movieImages'
import '../styles/movie-detail-page.css'

const MEMO_MAX_LENGTH = 500

// レビュースコアの選択肢（1〜10）
const RATING_SCORES = Array.from({ length: 10 }, (_, index) => index + 1)

// 同一人物が担当する複数ロールを1枚のカードにまとめた表示用データ
interface GroupedStaffMember {
  personId: number
  personName: string
  personImageUrl: string | null
  jobNames: string[]
}

// スタッフを人物単位でまとめ、複数ロールを集約する
const groupStaffMembers = (members: MovieStaffMember[]): GroupedStaffMember[] => {
  const grouped = new Map<number, GroupedStaffMember>()

  for (const member of members) {
    const existing = grouped.get(member.personId)
    if (existing) {
      // 重複するロール名は追加しない
      if (!existing.jobNames.includes(member.jobName)) {
        existing.jobNames.push(member.jobName)
      }
    } else {
      grouped.set(member.personId, {
        personId: member.personId,
        personName: member.personName,
        personImageUrl: member.personImageUrl,
        jobNames: [member.jobName],
      })
    }
  }

  return Array.from(grouped.values())
}

const fallbackText = (value: string, fallback: string): string => {
  const trimmed = value.trim()
  return trimmed.length > 0 ? trimmed : fallback
}

const formatCountries = (countries: string[]): string => {
  if (countries.length === 0) {
    return '未設定'
  }

  return countries.map((code) => countryCodeToJapaneseLabel(code)).join(' / ')
}

const formatLanguages = (languages: string[]): string => {
  if (languages.length === 0) {
    return '未設定'
  }

  return languages.map((code) => languageCodeToJapaneseLabel(code)).join(' / ')
}

// 外部サービスのレビュースコア（表示用）
type ExternalReviewScore = {
  source: string
  score: number
  voteCount: number | null
}

// 外部サービスのスコアは小数第1位まで表示する（例: 8 → 8.0）
const formatReviewScore = (score: number): string => score.toFixed(1)

// 投票数は3桁区切りで表示する（例: 11234 → 11,234）
const formatVoteCount = (voteCount: number): string => voteCount.toLocaleString('en-US')

// 上映時間（分）を「2時間5分」形式で表示する
const formatRuntime = (runtime: number | null): string => {
  if (runtime === null || runtime <= 0) {
    return '未設定'
  }

  const hours = Math.floor(runtime / 60)
  const minutes = runtime % 60

  if (hours > 0 && minutes > 0) {
    return `${hours}時間${minutes}分`
  }

  if (hours > 0) {
    return `${hours}時間`
  }

  return `${minutes}分`
}

export const MovieDetailPage = () => {
  const { id } = useParams()
  return <MovieDetail key={id} id={id} />
}

const MovieDetail = ({ id }: { id: string | undefined }) => {
  const { accountName, logout, roles } = useAuth()
  // 編集ボタンは Writer / Admin のみ表示する
  const canEdit = hasAnyRole(roles, WRITER_ROLES)
  const navigate = useNavigate()
  const [movie, setMovie] = useState<MovieDetail | null>(null)
  const [loading, setLoading] = useState(true)
  const [loadErrorMessage, setLoadErrorMessage] = useState<string | null>(null)
  const [isOwned, setIsOwned] = useState(false)
  const [hasMemo, setHasMemo] = useState(false)
  const [memoText, setMemoText] = useState('')
  const [myRating, setMyRating] = useState<number | null>(null)
  const [isSavingOwnership, setIsSavingOwnership] = useState(false)
  const [isSavingMemo, setIsSavingMemo] = useState(false)
  const [isSavingRating, setIsSavingRating] = useState(false)
  const [saveErrorMessage, setSaveErrorMessage] = useState<string | null>(null)
  const [saveNoticeMessage, setSaveNoticeMessage] = useState<string | null>(null)
  const [activeBackdropIndex, setActiveBackdropIndex] = useState(0)
  const [externalErrors, setExternalErrors] = useState({ scores: false, providers: false })

  const movieId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  const wishlist = useMovieWishlist(movieId)

  const memoLength = memoText.length
  const isMemoTooLong = memoLength > MEMO_MAX_LENGTH

  const directorDisplay = useMemo(() => {
    if (!movie || movie.directorNames.length === 0) {
      return '監督情報なし'
    }

    return movie.directorNames.join(' / ')
  }, [movie])

  // 同一人物の複数ロールを集約したスタッフ一覧
  const groupedStaffMembers = useMemo(
    () => (movie ? groupStaffMembers(movie.staffMembers) : []),
    [movie],
  )

  // 「世間の評価」に併記する外部サービスのスコア。取得済みの提供元だけを表示する
  const externalScores = useMemo<ExternalReviewScore[]>(() => {
    if (!movie) {
      return []
    }

    return [
      { source: 'TMDB', score: movie.tmdbReviewScore, voteCount: movie.tmdbVoteCount },
      { source: 'IMDb', score: movie.imdbReviewScore, voteCount: movie.imdbVoteCount },
    ].filter(
      (item): item is ExternalReviewScore => typeof item.score === 'number',
    )
  }, [movie])

  // ポスター: description が "poster" と一致（大文字小文字無視）する先頭の1枚
  const posterImage = useMemo<MovieImage | null>(() => {
    if (!movie) {
      return null
    }

    return (
      movie.images
        .filter((image) => image.description?.trim().toLowerCase() === 'poster')
        .sort(byMovieImageIdAscending)[0] ?? null
    )
  }, [movie])

  const backdropImages = useMemo(() => movie ? getMovieBackdropImages(movie.images) : [], [movie])

  const titleDisplay = movie ? fallbackText(movie.title, 'タイトル未設定') : 'タイトル未設定'
  const originalTitle = movie?.originalTitle.trim()
  // AllMovie の利用規約に従って一覧から除外し、同じ提供元は取得順の先頭を表示する。
  const movieExternalLinks = movie?.externalLinks
  const externalLinks = useMemo(() => {
    const providers = new Set<string>()
    return movieExternalLinks?.filter(({ providerKey }) => {
      if (providerKey === 'allmovie' || providers.has(providerKey)) {
        return false
      }
      providers.add(providerKey)
      return true
    }) ?? []
  }, [movieExternalLinks])
  const yearDisplay = movie?.productionYear ? movie.productionYear : '未設定'
  const runtimeDisplay = movie ? formatRuntime(movie.runtime) : '未設定'
  const countryDisplay = movie ? formatCountries(movie.productionCountries) : '未設定'
  const languageDisplay = movie ? formatLanguages(movie.languages) : '未設定'

  const deletingMemo = hasMemo && !memoText.trim()
  const canSaveMemo =
    !loading &&
    !isSavingMemo &&
    (hasMemo || memoText.trim().length > 0) &&
    movieId !== null &&
    !isMemoTooLong

  const loadDetail = useCallback(async () => {
    if (movieId === null) {
      setLoadErrorMessage('映画 ID が不正です。')
      setLoading(false)
      return
    }

    setLoading(true)
    setLoadErrorMessage(null)
    setSaveErrorMessage(null)

    try {
      const [detail, ownership, memo, review, [scores, providers]] = await Promise.all([
        getMovieCoreDetail(movieId),
        getMovieOwnership(movieId),
        getMovieMemo(movieId),
        getMyMovieReview(movieId),
        Promise.allSettled([
          getMovieExternalReviewScores(movieId),
          getMovieWatchProviders(movieId),
        ]),
      ])

      setMovie({
        ...detail,
        ...(scores.status === 'fulfilled' ? scores.value : {}),
        ...(providers.status === 'fulfilled' ? providers.value : {}),
      })
      setExternalErrors({ scores: scores.status === 'rejected', providers: providers.status === 'rejected' })
      setIsOwned(ownership !== null)
      setHasMemo(memo !== null)
      setMemoText(memo?.memo ?? '')
      setMyRating(review?.rating ?? null)
      setActiveBackdropIndex(0)
    } catch (error) {
      setLoadErrorMessage(
        error instanceof Error
          ? error.message
          : '映画詳細の取得に失敗しました。',
      )
    } finally {
      setLoading(false)
    }
  }, [movieId])

  useEffect(() => {
    const timerId = window.setTimeout(() => {
      void loadDetail()
    }, 0)

    return () => {
      window.clearTimeout(timerId)
    }
  }, [loadDetail])

  useEffect(() => {
    const pageSuffix = movie?.title || '映画詳細'
    document.title = buildPageTitle(pageSuffix)
  }, [movie?.title])

  const onToggleOwnership = async () => {
    if (movieId === null) {
      return
    }

    setIsSavingOwnership(true)
    setSaveErrorMessage(null)
    setSaveNoticeMessage(null)

    try {
      if (isOwned) {
        await deleteMovieOwnership(movieId)
        setIsOwned(false)
        setSaveNoticeMessage('未所有に更新しました。')
        return
      }

      await upsertMovieOwnership(movieId)
      setIsOwned(true)
      setSaveNoticeMessage('所有済みに更新しました。')
    } catch (error) {
      setSaveErrorMessage(
        error instanceof Error
          ? error.message
          : '所有状態の更新に失敗しました。',
      )
    } finally {
      setIsSavingOwnership(false)
    }
  }

  // 評価ボタン押下時の処理。同じスコアを再度押すと評価を削除する
  const onSelectRating = async (rating: number) => {
    if (movieId === null || isSavingRating) {
      return
    }

    setIsSavingRating(true)
    setSaveErrorMessage(null)
    setSaveNoticeMessage(null)

    try {
      if (myRating === rating) {
        await deleteMyMovieReview(movieId)
        setMyRating(null)
        setSaveNoticeMessage('評価を削除しました。')
        return
      }

      const result = await upsertMyMovieReview(movieId, rating)
      setMyRating(result.rating)
      setSaveNoticeMessage('評価を保存しました。')
    } catch (error) {
      setSaveErrorMessage(
        error instanceof Error ? error.message : '評価の保存に失敗しました。',
      )
    } finally {
      setIsSavingRating(false)
    }
  }

  const onSaveMemo = async () => {
    if (!canSaveMemo || movieId === null) {
      return
    }

    setIsSavingMemo(true)
    setSaveErrorMessage(null)
    setSaveNoticeMessage(null)

    try {
      if (deletingMemo) {
        await deleteMovieMemo(movieId)
        setMemoText('')
        setHasMemo(false)
        setSaveNoticeMessage('メモを削除しました。')
        return
      }
      const result = await saveMovieMemo(movieId, memoText)
      setMemoText(result.memo)
      setHasMemo(true)
      setSaveNoticeMessage('メモを保存しました。')
    } catch (error) {
      setSaveErrorMessage(
        error instanceof Error ? error.message : 'メモの保存に失敗しました。',
      )
    } finally {
      setIsSavingMemo(false)
    }
  }

  const activeBackdropImage =
    backdropImages.length > 0
      ? backdropImages[Math.min(activeBackdropIndex, backdropImages.length - 1)]
      : null

  const goPrevImage = () => {
    setActiveBackdropIndex((current) =>
      current === 0 ? backdropImages.length - 1 : current - 1,
    )
  }

  const goNextImage = () => {
    setActiveBackdropIndex((current) => (current + 1) % backdropImages.length)
  }

  return (
    <div className="theater-page movie-detail-shell">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar activeKey="movies" accountName={accountName} onLogout={logout} />

      <main id="main-content" className="theater-width movie-detail-main" tabIndex={-1}>
        <nav className="movie-detail-breadcrumb" aria-label="パンくずリスト">
          <Link to="/movies">映画</Link>
          <span aria-hidden="true">›</span>
          <span aria-current="page" className="text-clamp-2" title={movie && !loadErrorMessage ? titleDisplay : '映画詳細'}>{movie && !loadErrorMessage ? titleDisplay : '映画詳細'}</span>
        </nav>

        {loadErrorMessage ? (
          <section className="theater-panel movie-detail-status" role="alert">
            <p>{loadErrorMessage}</p>
            <button type="button" className="theater-button" onClick={() => void loadDetail()}>再読み込み</button>
          </section>
        ) : null}

        {loading ? (
          <p className="theater-panel movie-detail-status" role="status">映画詳細を読み込み中...</p>
        ) : null}

        {!loading && !loadErrorMessage && movie ? (
          <>
            <section className={`movie-detail-hero${activeBackdropImage ? ' has-backdrop' : ''}`}>
              {activeBackdropImage ? (
                <div className="movie-detail-hero-media" role="group" aria-label="作品画像">
                  <div className="movie-detail-hero-backdrop">
                    <ProcessingImage
                      imageId={activeBackdropImage.id}
                      processingStatus={activeBackdropImage.processingStatus}
                      processingError={activeBackdropImage.processingError}
                      src={activeBackdropImage.url}
                      alt={activeBackdropImage.altText}
                      onError={handleImageError}
                    />
                  </div>
                  {backdropImages.length > 1 ? (
                    <div className="movie-detail-gallery-controls">
                      <button type="button" className="theater-icon-button" onClick={goPrevImage} aria-label="前の画像">
                        <span className="material-symbols-outlined" aria-hidden="true">chevron_left</span>
                      </button>
                      <span aria-live="polite">{activeBackdropIndex + 1} / {backdropImages.length}</span>
                      <button type="button" className="theater-icon-button" onClick={goNextImage} aria-label="次の画像">
                        <span className="material-symbols-outlined" aria-hidden="true">chevron_right</span>
                      </button>
                    </div>
                  ) : null}
                </div>
              ) : null}

              <div className="movie-detail-hero-content">
                <div className="catalog-tile-poster movie-detail-hero-poster" title={posterImage ? undefined : '画像未登録'}>
                  {posterImage ? (
                    <ProcessingImage
                      imageId={posterImage.id}
                      processingStatus={posterImage.processingStatus}
                      processingError={posterImage.processingError}
                      src={posterImage.url}
                      alt={posterImage.altText}
                      onError={handleImageError}
                    />
                  ) : (
                    <span className="material-symbols-outlined" aria-hidden="true">theaters</span>
                  )}
                </div>
                <div className="movie-detail-hero-text">
                  <h1 className="theater-title text-clamp-2" title={titleDisplay}>{titleDisplay}</h1>
                  {originalTitle && originalTitle !== titleDisplay ? (
                    <p className="movie-detail-original text-clamp-2" title={originalTitle}>{originalTitle}</p>
                  ) : null}
                  <dl className="movie-detail-facts">
                    <div><dt>制作年</dt><dd>{yearDisplay}</dd></div>
                    <div><dt>上映時間</dt><dd>{runtimeDisplay}</dd></div>
                    <div><dt>制作国</dt><dd>{countryDisplay}</dd></div>
                    <div><dt>使用言語</dt><dd>{languageDisplay}</dd></div>
                    <div className="movie-detail-director"><dt>監督</dt><dd>{directorDisplay}</dd></div>
                    {movie.series.length > 0 ? (
                      <div>
                        <dt>シリーズ</dt>
                        <dd className="movie-detail-chips">
                          {movie.series.map((series) => (
                            <Link key={series.id} to={`/series/${series.id}`}>{series.name}</Link>
                          ))}
                        </dd>
                      </div>
                    ) : null}
                    {movie.tags.length > 0 ? (
                      <div>
                        <dt>タグ</dt>
                        <dd className="movie-detail-chips">
                          {movie.tags.map((tag) => (
                            <Link key={tag.id} to={`/tags/${tag.id}/movies`}>{tag.name}</Link>
                          ))}
                        </dd>
                      </div>
                    ) : null}
                  </dl>

                  <div className="movie-detail-actions">
                    <a className="theater-button theater-button-primary" href="#watch-options">
                      <span className="material-symbols-outlined" aria-hidden="true">play_arrow</span>
                      視聴方法を見る
                    </a>
                    <button
                      type="button"
                      className="theater-button"
                      onClick={() => void wishlist.toggle()}
                      disabled={wishlist.isLoading || wishlist.isSaving}
                      aria-pressed={wishlist.isWishlisted}
                    >
                      <span className="material-symbols-outlined" aria-hidden="true">{wishlist.isWishlisted ? 'favorite' : 'favorite_border'}</span>
                      {wishlist.isSaving ? '更新中...' : wishlist.isWishlisted ? 'ほしい登録済み' : 'ほしい'}
                    </button>
                    <button
                      type="button"
                      className="theater-button"
                      onClick={() => void onToggleOwnership()}
                      disabled={isSavingOwnership}
                      aria-pressed={isOwned}
                    >
                      <span className="material-symbols-outlined" aria-hidden="true">{isOwned ? 'check_circle' : 'inventory_2'}</span>
                      {isSavingOwnership ? '更新中...' : isOwned ? '所有済み' : '未所有'}
                    </button>
                  </div>
                  {friendsEnabled && <FriendOwners movieId={movie.id} />}
                  {wishlist.errorMessage ? <p className="movie-detail-error-text" role="alert">{wishlist.errorMessage}</p> : null}
                </div>
              </div>
              {canEdit ? (
                <button type="button" className="theater-button movie-detail-edit-button" onClick={() => void navigate(`/movies/${movie.id}/edit`)}>
                  <span className="material-symbols-outlined" aria-hidden="true">edit</span>
                  作品を編集
                </button>
              ) : null}
            </section>

            <nav className="movie-detail-shortcuts" aria-label="作品内の移動">
              <a href="#movie-overview">あらすじ</a>
              <a href="#watch-options">配信・放送予定</a>
              <a href="#my-record">評価・メモ</a>
              <a href="#movie-cast">キャスト</a>
              <a href="#movie-staff">スタッフ</a>
            </nav>

            <div className="movie-detail-content">
              <section className="theater-panel movie-detail-overview" id="movie-overview">
                <h2>あらすじ</h2>
                <p>{fallbackText(movie.overview, 'あらすじ情報は未登録です。')}</p>
              </section>

              <MovieViewingOptions
                movieId={movie.id}
                groups={movie.watchProviders}
                watchPageUrl={movie.watchPageUrl}
                providersFailed={externalErrors.providers}
                canEdit={canEdit}
              />

              <div className="movie-detail-sidebar">
                <aside className="theater-panel movie-detail-record" id="my-record" aria-labelledby="movie-detail-record-title">
                  <h2 id="movie-detail-record-title">評価・メモ</h2>
                  {externalScores.length > 0 ? (
                    <section className="movie-detail-external-score">
                      <h3>世間の評価</h3>
                      {externalScores.map((externalScore) => (
                        <div key={externalScore.source} className="movie-detail-score-row">
                          <div>
                            <span className="movie-detail-external-score-source">{externalScore.source}</span>
                            {typeof externalScore.voteCount === 'number' ? (
                              <small className="movie-detail-external-score-votes">{formatVoteCount(externalScore.voteCount)} votes</small>
                            ) : null}
                          </div>
                          <p className="movie-detail-score">
                            <strong className="movie-detail-external-score-number">{formatReviewScore(externalScore.score)}</strong>
                            <small> / 10</small>
                          </p>
                        </div>
                      ))}
                    </section>
                  ) : (
                    <p className="movie-detail-help">
                      {externalErrors.scores ? '外部評価を取得できませんでした。' : '外部評価はありません。'}
                    </p>
                  )}

                  <section className="movie-detail-rating">
                    <h3><span className="material-symbols-outlined" aria-hidden="true">star</span>マイ評価</h3>
                    <div className="movie-detail-rating-grid" role="group" aria-label="レビュースコア（1〜10）">
                      {RATING_SCORES.map((score) => (
                        <button
                          key={score}
                          type="button"
                          className={`theater-button${myRating === score ? ' selected' : ''}`}
                          onClick={() => void onSelectRating(score)}
                          disabled={isSavingRating}
                          aria-pressed={myRating === score}
                          aria-label={`スコア ${score}`}
                        >
                          {score}
                        </button>
                      ))}
                    </div>
                    <p className="movie-detail-help">同じ点数をもう一度押すと評価を解除できます。</p>
                  </section>

                  {friendsEnabled && <MovieSharingPanel movieId={movie.id} owned={isOwned} />}
                  <form className="movie-detail-memo" onSubmit={(event) => { event.preventDefault(); void onSaveMemo() }}>
                    <label htmlFor="movie-detail-memo">
                      <span className="material-symbols-outlined" aria-hidden="true">edit_note</span>メモ
                    </label>
                    <textarea
                      id="movie-detail-memo"
                      aria-describedby={isMemoTooLong ? 'movie-detail-memo-length movie-detail-memo-validation' : 'movie-detail-memo-length'}
                      aria-invalid={isMemoTooLong}
                      disabled={isSavingMemo}
                      value={memoText}
                      onChange={(event) => setMemoText(event.target.value)}
                      placeholder="作品についてのメモを書く"
                    />
                    <div className="movie-detail-memo-footer">
                      <p id="movie-detail-memo-length" className={isMemoTooLong ? 'movie-detail-error-text' : undefined}>
                        {memoLength}/{MEMO_MAX_LENGTH}
                      </p>
                      <button type="submit" className="theater-button" disabled={!canSaveMemo}>
                        {isSavingMemo ? '更新中...' : deletingMemo ? '削除する' : '保存する'}
                      </button>
                    </div>
                    <p className="movie-detail-help">メモは自分だけが閲覧できます。空にして削除できます。</p>
                    {isMemoTooLong ? (
                      <p id="movie-detail-memo-validation" className="movie-detail-error-text">500文字以内で入力してください。</p>
                    ) : null}
                  </form>
                  {saveErrorMessage ? <p className="movie-detail-error-text" role="alert">{saveErrorMessage}</p> : null}
                  <p className="movie-detail-save-notice" role="status">{saveNoticeMessage}</p>
                </aside>
                {externalLinks.length > 0 ? (
                  <section className="theater-panel movie-detail-external-links" aria-labelledby="movie-detail-links-title">
                    <h2 id="movie-detail-links-title">外部リンク</h2>
                    <ExternalLinkList links={externalLinks} layout="rows" />
                  </section>
                ) : null}
              </div>

              <section className="theater-panel movie-detail-credits" id="movie-cast">
                <TileScroller
                  items={movie.castMembers}
                  renderItem={(member) => (
                    <PersonCard
                      name={member.personName}
                      subtitle={member.roleName}
                      imageUrl={member.personImageUrl}
                      linkTo={`/persons/${member.personId}`}
                    />
                  )}
                  getItemKey={(member, index) => `cast-${member.personId}-${index}`}
                  title="キャスト"
                  ariaLabelPrefix="キャスト"
                  emptyMessage="キャスト情報は未登録です。"
                  scrollContainerClassName="credit-scroll"
                />
              </section>

              <section className="theater-panel movie-detail-credits" id="movie-staff">
                <TileScroller
                  items={groupedStaffMembers}
                  renderItem={(member) => (
                    <PersonCard
                      name={member.personName}
                      subtitle={member.jobNames.join(' / ')}
                      imageUrl={member.personImageUrl}
                      linkTo={`/persons/${member.personId}`}
                    />
                  )}
                  getItemKey={(member) => member.personId}
                  title="スタッフ"
                  ariaLabelPrefix="スタッフ"
                  emptyMessage="スタッフ情報は未登録です。"
                  scrollContainerClassName="credit-scroll"
                />
              </section>
            </div>
          </>
        ) : null}
      </main>

      <Footer />
    </div>
  )
}
