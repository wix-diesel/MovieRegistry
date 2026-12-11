import { useEffect, useMemo, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { WRITER_ROLES, hasAnyRole } from '../auth/roles'
import { FilmographySection } from '../components/main/FilmographySection'
import { Footer } from '../components/main/Footer'
import { InternalNoteEditor } from '../components/main/InternalNoteEditor'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { PersonHero } from '../components/main/PersonHero'
import { RatingSelector } from '../components/main/RatingSelector'
import { buildPageTitle } from '../config/appConfig'
import type { PersonDetail, PersonMovieCredits } from '../models/personDetail'
import {
  getPersonDetail,
  getPersonFilmography,
  getUserPersonReview,
  upsertUserPersonReview,
} from '../services/personService'
import '../styles/collection.css'
import '../styles/person-detail-page.css'

const buildRoleLabel = (credits: PersonMovieCredits | null): string => {
  if (!credits) {
    return '-'
  }

  const roles = new Set<string>()
  credits.crew.forEach((credit) => {
    credit.job
      .split('/')
      .map((role) => role.trim())
      .filter((role) => role.length > 0)
      .forEach((role) => roles.add(role))
  })

  if (credits.cast.length > 0) {
    roles.add('Actor')
  }

  return roles.size > 0 ? Array.from(roles).join(' / ') : '-'
}

export const PersonDetailPage = () => {
  const { id } = useParams()
  const { accountName, logout, roles } = useAuth()
  // 編集ボタンは Writer / Admin のみ表示する
  const canEdit = hasAnyRole(roles, WRITER_ROLES)
  const [person, setPerson] = useState<PersonDetail | null>(null)
  const [filmography, setFilmography] = useState<PersonMovieCredits | null>(null)
  const [rating, setRating] = useState<number | null>(null)
  const [internalNote, setInternalNote] = useState('')
  const [loadErrorMessage, setLoadErrorMessage] = useState<string | null>(null)
  const [filmographyError, setFilmographyError] = useState<string | null>(null)
  const [reviewError, setReviewError] = useState<string | null>(null)
  const [saveErrorMessage, setSaveErrorMessage] = useState<string | null>(null)
  const [saveNoticeMessage, setSaveNoticeMessage] = useState<string | null>(null)
  const [isLoadingPerson, setIsLoadingPerson] = useState(true)
  const [isLoadingFilmography, setIsLoadingFilmography] = useState(true)
  const [isLoadingReview, setIsLoadingReview] = useState(true)
  const [isSavingRating, setIsSavingRating] = useState(false)
  const [isSavingNote, setIsSavingNote] = useState(false)
  const [reloadToken, setReloadToken] = useState(0)

  const personId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  const roleLabel = useMemo(() => buildRoleLabel(filmography), [filmography])

  useEffect(() => {
    let cancelled = false
    const timerId = window.setTimeout(() => {
      if (personId === null) {
        setLoadErrorMessage('人物 ID が不正です。')
        setIsLoadingPerson(false)
        return
      }

      setLoadErrorMessage(null)
      setFilmographyError(null)
      setReviewError(null)
      setSaveErrorMessage(null)
      setSaveNoticeMessage(null)
      setIsLoadingPerson(true)
      setIsLoadingFilmography(true)
      setIsLoadingReview(true)

      void getPersonDetail(personId).then((result) => {
        if (!cancelled) setPerson(result)
      }).catch((error: unknown) => {
        if (!cancelled) {
          setPerson(null)
          setLoadErrorMessage(error instanceof Error ? error.message : '人物情報の取得に失敗しました。')
        }
      }).finally(() => {
        if (!cancelled) setIsLoadingPerson(false)
      })

      void getPersonFilmography(personId).then((result) => {
        if (!cancelled) setFilmography(result)
      }).catch(() => {
        if (!cancelled) {
          setFilmography(null)
          setFilmographyError('フィルモグラフィーの取得に失敗しました。')
        }
      }).finally(() => {
        if (!cancelled) setIsLoadingFilmography(false)
      })

      void getUserPersonReview(personId).then((review) => {
        if (!cancelled) {
          setRating(review?.rating ?? null)
          setInternalNote(review?.internalNote ?? '')
        }
      }).catch(() => {
        if (!cancelled) {
          setReviewError('レビュー情報の取得に失敗しました。')
          setRating(null)
          setInternalNote('')
        }
      }).finally(() => {
        if (!cancelled) setIsLoadingReview(false)
      })
    }, 0)

    return () => {
      cancelled = true
      window.clearTimeout(timerId)
    }
  }, [personId, reloadToken])

  useEffect(() => {
    const pageSuffix = person?.name ? `Person Detail - ${person.name}` : 'Person Detail'
    document.title = buildPageTitle(pageSuffix)
  }, [person?.name])

  const canSaveReview = personId !== null && rating !== null

  const handleSaveRating = async () => {
    if (!canSaveReview || personId === null || rating === null) {
      setSaveErrorMessage('評価を選択してください。')
      return
    }

    setIsSavingRating(true)
    setSaveErrorMessage(null)
    setSaveNoticeMessage(null)

    try {
      const saved = await upsertUserPersonReview(personId, {
        rating,
        internalNote,
      })
      setRating(saved.rating)
      setInternalNote(saved.internalNote ?? internalNote)
      setSaveNoticeMessage('評価を保存しました。')
    } catch (error) {
      setSaveErrorMessage(
        error instanceof Error ? error.message : '評価の保存に失敗しました。',
      )
    } finally {
      setIsSavingRating(false)
    }
  }

  const handleSaveNote = async () => {
    if (!canSaveReview || personId === null || rating === null) {
      setSaveErrorMessage('評価を選択してからメモを保存してください。')
      return
    }

    setIsSavingNote(true)
    setSaveErrorMessage(null)
    setSaveNoticeMessage(null)

    try {
      const saved = await upsertUserPersonReview(personId, {
        rating,
        internalNote,
      })
      setRating(saved.rating)
      setInternalNote(saved.internalNote ?? internalNote)
      setSaveNoticeMessage('メモを保存しました。')
    } catch (error) {
      setSaveErrorMessage(
        error instanceof Error ? error.message : 'メモの保存に失敗しました。',
      )
    } finally {
      setIsSavingNote(false)
    }
  }

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar activeKey="people" accountName={accountName} onLogout={logout} />

      <main id="main-content" className="theater-width collection-main person-detail-main" tabIndex={-1}>
        <nav className="collection-breadcrumbs" aria-label="パンくずリスト">
          <Link to="/people">人物</Link>
          <span aria-current="page">{person?.id === personId ? person.name : '人物詳細'}</span>
        </nav>

        {loadErrorMessage && (
          <section className="theater-panel collection-list-error" role="alert">
            <p>{loadErrorMessage}</p>
            {personId !== null && (
              <button className="theater-button" type="button" onClick={() => setReloadToken((prev) => prev + 1)}>
                再読み込み
              </button>
            )}
          </section>
        )}

        {isLoadingPerson && (
          <p className="theater-panel collection-list-message" role="status">人物情報を読み込み中...</p>
        )}

        {!isLoadingPerson && !loadErrorMessage && person && person.id === personId ? (
          <>
            <PersonHero person={person} roleLabel={isLoadingFilmography ? '-' : roleLabel} canEdit={canEdit} />

            <FilmographySection
              personId={person.id}
              crewCredits={filmography?.crew ?? []}
              castCredits={filmography?.cast ?? []}
              isLoading={isLoadingFilmography}
              errorMessage={filmographyError}
            />

            <section className="person-profile" aria-label="マイ評価とメモ">
              {isLoadingReview ? (
                <p className="theater-panel collection-list-message" role="status">レビュー情報を読み込み中...</p>
              ) : (
                <div className="person-profile-grid">
                  <RatingSelector
                    selectedRating={rating}
                    onSelect={setRating}
                    onSave={handleSaveRating}
                    isSaving={isSavingRating}
                    isDisabled={!canSaveReview || isSavingNote}
                  />
                  <InternalNoteEditor
                    value={internalNote}
                    onChange={setInternalNote}
                    onSave={handleSaveNote}
                    isSaving={isSavingNote}
                    isDisabled={!canSaveReview || isSavingRating}
                  />
                </div>
              )}
              {reviewError ? <p className="collection-error" role="alert">{reviewError}</p> : null}
              {saveNoticeMessage ? (
                <p role="status">{saveNoticeMessage}</p>
              ) : null}
              {saveErrorMessage ? (
                <p className="collection-error" role="alert">{saveErrorMessage}</p>
              ) : null}
            </section>
          </>
        ) : null}
      </main>

      <Footer />
    </div>
  )
}
