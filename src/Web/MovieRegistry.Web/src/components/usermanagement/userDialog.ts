import { useRef, useState } from 'react'
import type { AdminUserRole } from '../../models/adminUser'
import { ApiError } from '../../services/httpClient'

/** ロール選択肢（表示順） */
export const ROLE_OPTIONS: readonly AdminUserRole[] = ['Admin', 'Writer', 'User']

/**
 * ダイアログの送信状態を扱う。
 * ApiError のメッセージをそのまま表示し、それ以外は fallbackMessage を表示する。
 */
export const useDialogSubmit = (fallbackMessage: string) => {
  const [submitError, setSubmitError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const inFlight = useRef(false)

  const runSubmit = async (action: () => Promise<void>) => {
    if (inFlight.current) return
    inFlight.current = true
    setSubmitError(null)
    setSubmitting(true)
    try {
      await action()
    } catch (err) {
      setSubmitError(err instanceof ApiError ? err.message : fallbackMessage)
    } finally {
      inFlight.current = false
      setSubmitting(false)
    }
  }

  return { submitting, submitError, setSubmitError, runSubmit }
}
