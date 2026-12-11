import { useEffect, useRef } from 'react'
import type { ReactNode, RefObject } from 'react'

interface UserDialogShellProps {
  /** aria-labelledby に使う見出しの id */
  titleId: string
  title: string
  onClose?: () => void
  initialFocusRef?: RefObject<HTMLElement | null>
  dismissOnBackdrop?: boolean
  /** 見出しより下に表示する内容（本文とフッター） */
  children: ReactNode
}

/**
 * ユーザー管理ダイアログの外枠。
 * オーバーレイ・見出し・閉じるボタンまでを共通で描画する。
 */
export const UserDialogShell = ({
  titleId, title, onClose, initialFocusRef, dismissOnBackdrop = true, children,
}: UserDialogShellProps) => {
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
    <dialog
      ref={dialog}
      className="theater-panel user-dialog"
      aria-labelledby={titleId}
      onCancel={event => {
        event.preventDefault()
        onClose?.()
      }}
      onClick={event => {
        if (dismissOnBackdrop && event.target === event.currentTarget) onClose?.()
      }}
    >
      <header className="user-dialog__header">
        <h2 id={titleId}>{title}</h2>
        <button type="button" className="theater-icon-button" onClick={onClose} disabled={!onClose} aria-label="閉じる">
          <span className="material-symbols-outlined" aria-hidden="true">close</span>
        </button>
      </header>
      {children}
    </dialog>
  )
}

/** 送信失敗時のエラー表示。message が null のときは何も描画しない */
export const UserDialogError = ({ message }: { message: string | null }) =>
  message ? (
    <div className="settings-notice settings-error" role="alert">
      {message}
    </div>
  ) : null

interface UserDialogFooterBaseProps {
  onClose: () => void
  submitting: boolean
  confirmDisabled?: boolean
  /** 主ボタンのラベル（通常時 / 処理中） */
  confirmLabel: string
  submittingLabel: string
}

// variant を判別キーにして、danger のときだけ onConfirm を必須にする。
// submit は type="submit" で親フォームが処理するため onConfirm を受け取らない。
type UserDialogFooterProps = UserDialogFooterBaseProps &
  (
    | { variant: 'submit'; onConfirm?: never }
    | { variant: 'danger'; onConfirm: () => void }
  )

/** キャンセルと主ボタンを並べたフッター */
export const UserDialogFooter = ({
  onClose,
  submitting,
  confirmDisabled,
  confirmLabel,
  submittingLabel,
  variant,
  onConfirm,
}: UserDialogFooterProps) => (
  <footer className="user-dialog__footer">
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
      disabled={submitting || confirmDisabled}
    >
      {submitting ? submittingLabel : confirmLabel}
    </button>
  </footer>
)
