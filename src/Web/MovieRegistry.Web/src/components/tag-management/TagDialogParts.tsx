import { useEffect, useRef } from 'react'
import type { ReactNode, RefObject } from 'react'

interface TagDialogShellProps {
  titleId: string
  title: string
  submitting: boolean
  initialFocusRef?: RefObject<HTMLElement | null>
  onClose: () => void
  children: ReactNode
}

export function TagDialogShell({ titleId, title, submitting, initialFocusRef, onClose, children }: TagDialogShellProps) {
  const dialog = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const element = dialog.current
    const opener = document.activeElement
    element?.showModal()
    initialFocusRef?.current?.focus()
    return () => {
      if (element?.open) element.close()
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus({ preventScroll: true })
    }
  }, [initialFocusRef])

  return (
    <dialog className="tag-dialog theater-panel" ref={dialog} aria-labelledby={titleId}
      onCancel={event => {
        event.preventDefault()
        if (!submitting) onClose()
      }}>
      <div className="settings-stack">
        <h2 id={titleId}>{title}</h2>
        {children}
      </div>
    </dialog>
  )
}

/** 送信失敗時のエラー表示。message が null のときは何も描画しない */
export const TagDialogError = ({ message }: { message: string | null }) =>
  message ? (
    <div className="settings-notice settings-error" role="alert">
      {message}
    </div>
  ) : null

interface TagDialogFooterProps {
  onClose: () => void
  submitting: boolean
  confirmLabel: string
  submittingLabel: string
  variant: 'submit' | 'danger'
  onConfirm?: () => void
}

/** キャンセルと主ボタンを並べたフッター */
export const TagDialogFooter = ({
  onClose,
  submitting,
  confirmLabel,
  submittingLabel,
  variant,
  onConfirm,
}: TagDialogFooterProps) => (
  <footer className="settings-actions tag-dialog-actions">
    <button
      type="button"
      className="theater-button"
      onClick={onClose}
      disabled={submitting}
    >
      キャンセル
    </button>
    <button
      type={variant === 'submit' ? 'submit' : 'button'}
      className={`theater-button ${variant === 'danger' ? 'settings-error' : 'theater-button-primary'}`}
      onClick={variant === 'danger' ? onConfirm : undefined}
      disabled={submitting}
    >
      {submitting ? submittingLabel : confirmLabel}
    </button>
  </footer>
)
