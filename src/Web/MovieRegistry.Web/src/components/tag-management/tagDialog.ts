import { useState } from 'react'
import { ApiError } from '../../services/httpClient'

/** ダイアログの送信状態を扱う。ApiError のメッセージをそのまま表示し、それ以外は fallbackMessage を表示する。 */
export const useTagDialogSubmit = (fallbackMessage: string) => {
  const [submitError, setSubmitError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)

  const runSubmit = async (action: () => Promise<void>) => {
    setSubmitError(null)
    setSubmitting(true)
    try {
      await action()
    } catch (err) {
      setSubmitError(err instanceof ApiError ? err.message : fallbackMessage)
    } finally {
      setSubmitting(false)
    }
  }

  return { submitting, submitError, setSubmitError, runSubmit }
}
