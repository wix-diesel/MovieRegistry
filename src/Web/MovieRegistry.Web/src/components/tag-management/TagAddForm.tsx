import { useState } from 'react'
import { ApiError } from '../../services/httpClient'

interface TagAddFormProps {
  disabled: boolean
  onAdd: (name: string) => Promise<void>
}

/** 新規タグ追加フォーム */
export const TagAddForm = ({ onAdd, disabled }: TagAddFormProps) => {
  const [name, setName] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!name.trim()) {
      setError('タグ名を入力してください。')
      return
    }

    setSubmitting(true)
    setError(null)
    try {
      await onAdd(name)
      setName('')
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'タグの追加に失敗しました。')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <form className="settings-stack" onSubmit={e => void handleSubmit(e)}>
      <div className="settings-actions tag-management-add-form">
        <label className="settings-field">
          新しいタグ名
          <input
            type="text"
            placeholder="タグ名"
            value={name}
            onChange={e => {
              setName(e.target.value)
              if (error) setError(null)
            }}
            disabled={submitting}
          />
        </label>
        <button type="submit" className="theater-button theater-button-primary" disabled={disabled || submitting}>
          {submitting ? '追加中...' : 'タグを追加'}
        </button>
      </div>
      {error ? <p className="settings-error" role="alert">{error}</p> : null}
    </form>
  )
}
