import { handleImageError } from '../../constants/image'
import { CatalogEditorDialog } from '../catalog-edit/CatalogEditorDialog'
import { Link } from 'react-router-dom'
import { useEffect, useState } from 'react'
import { POSITION_OPTIONS } from '../../constants/movieEditOptions'
import type { PersonSearchCandidate } from '../../models/person'
import { searchPersons } from '../../services/personService'

export type CastStaffRoleType = 'staff' | 'cast'

export interface CastStaffDialogResult {
  personId: number
  role: string
  characterName: string
  /** 選択された人物の氏名（保存前のローカル表示用） */
  personName: string
  /** 選択された人物の画像 URL（保存前のローカル表示用） */
  personImageUrl: string | null
}

interface CastStaffDialogProps {
  mode: 'add' | 'edit'
  initialRoleType?: CastStaffRoleType
  initialPerson?: PersonSearchCandidate | null
  initialPositionRole?: string
  initialCharacterName?: string
  onCancel: () => void
  onSubmit: (result: CastStaffDialogResult) => Promise<void>
}

const SEARCH_DEBOUNCE_MS = 300

export const CastStaffDialog = ({
  mode,
  initialRoleType = 'staff',
  initialPerson = null,
  initialPositionRole = '',
  initialCharacterName = '',
  onCancel,
  onSubmit,
}: CastStaffDialogProps) => {
  const [searchText, setSearchText] = useState('')
  const [candidates, setCandidates] = useState<PersonSearchCandidate[]>([])
  const [isSearching, setIsSearching] = useState(false)
  const [hasSearched, setHasSearched] = useState(false)
  const [searchError, setSearchError] = useState(false)
  const [selectedPerson, setSelectedPerson] = useState<PersonSearchCandidate | null>(
    initialPerson,
  )
  const [roleType, setRoleType] = useState<CastStaffRoleType>(initialRoleType)
  const [positionRole, setPositionRole] = useState(initialPositionRole)
  const [characterName, setCharacterName] = useState(initialCharacterName)
  const [validationError, setValidationError] = useState<string | null>(null)
  const [submitError, setSubmitError] = useState<string | null>(null)
  const [isSubmitting, setIsSubmitting] = useState(false)

  const handleSearchTextChange = (value: string) => {
    setSearchText(value)
    setCandidates([])
    setHasSearched(false)
    setSearchError(false)
    setIsSearching(Boolean(value.trim()))
  }

  useEffect(() => {
    const query = searchText.trim()
    if (!query) return

    let active = true
    const timerId = window.setTimeout(async () => {
      try {
        const results = await searchPersons(query)
        if (active) {
          setCandidates(results)
          setHasSearched(true)
        }
      } catch {
        if (active) setSearchError(true)
      } finally {
        if (active) setIsSearching(false)
      }
    }, SEARCH_DEBOUNCE_MS)

    return () => {
      active = false
      window.clearTimeout(timerId)
    }
  }, [searchText])

  const handleSelectCandidate = (candidate: PersonSearchCandidate) => {
    setSelectedPerson(candidate)
    handleSearchTextChange('')
    setValidationError(null)
  }

  const handleSubmit = async () => {
    if (!selectedPerson) {
      setValidationError('人物を選択してください。')
      return
    }

    if (roleType === 'staff' && !positionRole) {
      setValidationError('ポジションを選択してください。')
      return
    }

    if (roleType === 'cast' && characterName.trim().length === 0) {
      setValidationError('役名を入力してください。')
      return
    }

    setValidationError(null)
    setSubmitError(null)
    setIsSubmitting(true)

    try {
      await onSubmit({
        personId: selectedPerson.id,
        role: roleType === 'cast' ? 'Cast' : positionRole,
        characterName: roleType === 'cast' ? characterName.trim() : '',
        personName: selectedPerson.name,
        personImageUrl: selectedPerson.primaryImageUrl,
      })
    } catch (error) {
      setSubmitError(
        error instanceof Error ? error.message : '保存に失敗しました。再度お試しください。',
      )
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <CatalogEditorDialog titleId="cast-staff-dialog-title" pending={isSubmitting} onCancel={onCancel}>
      <div className="catalog-editor-stack">
        <h2 id="cast-staff-dialog-title">{mode === 'add' ? 'クレジットを追加' : 'クレジットを編集'}</h2>

        <fieldset className="catalog-editor-stack" disabled={isSubmitting}>
          <legend>クレジット種別</legend>
          <div className="catalog-editor-button-row">
            <button type="button" className="theater-button" aria-pressed={roleType === 'cast'} onClick={() => setRoleType('cast')}>
              キャスト
            </button>
            <button type="button" className="theater-button" aria-pressed={roleType === 'staff'} onClick={() => setRoleType('staff')}>
              スタッフ
            </button>
          </div>
        </fieldset>

        <div className="catalog-editor-field">
          <label htmlFor="cast-staff-search">人物名</label>
          <input
            id="cast-staff-search"
            type="search"
            placeholder="人物名を検索"
            value={searchText}
            onChange={(event) => handleSearchTextChange(event.target.value)}
            autoComplete="off"
            disabled={isSubmitting}
          />
          {isSearching ? <p className="catalog-editor-help" role="status">検索中...</p> : null}
          {searchError ? <p className="catalog-editor-field-error" role="alert">人物を検索できませんでした。</p> : null}
          {hasSearched && candidates.length === 0 ? <p className="catalog-editor-empty" role="status">該当する人物が見つかりません。</p> : null}
          {candidates.length > 0 ? (
            <ul className="catalog-editor-search-results" aria-label="人物の検索結果">
              {candidates.map((candidate) => (
                <li key={candidate.id}>
                  <button
                    type="button"
                    className="theater-button catalog-editor-result"
                    disabled={isSubmitting}
                    onClick={() => {
                      handleSelectCandidate(candidate)
                      document.getElementById('cast-staff-search')?.focus()
                    }}
                  >
                    {candidate.primaryImageUrl ? (
                      <img className="catalog-editor-avatar" src={candidate.primaryImageUrl} alt="" onError={handleImageError} />
                    ) : (
                      <span className="material-symbols-outlined catalog-editor-avatar" aria-hidden="true">person</span>
                    )}
                    {candidate.name}
                  </button>
                </li>
              ))}
            </ul>
          ) : null}
          {selectedPerson ? <p className="catalog-editor-selection" role="status">選択中：{selectedPerson.name}</p> : null}
        </div>

        <div className="catalog-editor-field">
          {roleType === 'staff' ? (
            <>
              <label htmlFor="cast-staff-position">役職</label>
              <select id="cast-staff-position" value={positionRole} onChange={(event) => setPositionRole(event.target.value)} disabled={isSubmitting}>
                <option value="">役職を選択</option>
                {POSITION_OPTIONS.map((option) => (
                  <option key={option.role} value={option.role}>{option.label}</option>
                ))}
              </select>
            </>
          ) : (
            <>
              <label htmlFor="cast-staff-character">役名</label>
              <input id="cast-staff-character" value={characterName} onChange={(event) => setCharacterName(event.target.value)} disabled={isSubmitting} />
            </>
          )}
        </div>

        <p className="catalog-editor-help">
          候補にない人物は<Link className="theater-section-link" to="/persons/new">人物を登録</Link>から追加できます。
        </p>
        {validationError ? <p className="catalog-editor-field-error" role="alert">{validationError}</p> : null}
        {submitError ? <p className="catalog-editor-field-error" role="alert">{submitError}</p> : null}

        <div className="catalog-editor-actions">
          <button type="button" className="theater-button" onClick={onCancel} disabled={isSubmitting}>キャンセル</button>
          <button type="button" className="theater-button theater-button-primary" onClick={() => void handleSubmit()} disabled={isSubmitting}>
            {isSubmitting ? '保存中...' : 'クレジットを保存'}
          </button>
        </div>
      </div>
    </CatalogEditorDialog>
  )
}
