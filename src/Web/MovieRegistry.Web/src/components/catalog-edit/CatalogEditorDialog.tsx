import { useEffect, useRef } from 'react'
import type { ReactNode } from 'react'

interface CatalogEditorDialogProps {
  titleId: string
  pending: boolean
  onCancel: () => void
  children: ReactNode
}

export const CatalogEditorDialog = ({ titleId, pending, onCancel, children }: CatalogEditorDialogProps) => {
  const ref = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const dialog = ref.current
    const opener = document.activeElement
    dialog?.showModal()
    dialog?.querySelector<HTMLInputElement>('input[type="search"]')?.focus()
    return () => {
      if (dialog?.open) dialog.close()
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus({ preventScroll: true })
    }
  }, [])

  return (
    <dialog
      ref={ref}
      className="theater-panel catalog-editor-dialog"
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault()
        if (!pending) onCancel()
      }}
    >
      {children}
    </dialog>
  )
}
