import { useEffect, useId, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { documentKindLabels } from '../../models/document'
import type { DocumentReference, DocumentVersion } from '../../models/document'
import { DocumentView } from './DocumentView'

type DocumentDialogButtonProps = {
  document: DocumentReference | DocumentVersion
  disabled?: boolean
}

function DocumentDialog({ document: selected, onClose }: {
  document: DocumentDialogButtonProps['document']
  onClose: () => void
}) {
  const dialogRef = useRef<HTMLDialogElement>(null)
  const titleId = useId()

  useEffect(() => {
    const dialog = dialogRef.current
    const opener = document.activeElement
    dialog?.showModal()
    return () => {
      if (dialog?.open) dialog.close()
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus({ preventScroll: true })
    }
  }, [])

  return createPortal(
    <dialog ref={dialogRef} className="theater-panel document-dialog"
      aria-labelledby={titleId} onCancel={event => {
        event.preventDefault()
        onClose()
      }}>
      <div className="document-dialog-header">
        <h2 id={titleId}>{documentKindLabels[selected.kind]}（第{selected.version}版）</h2>
        <button type="button" className="theater-button" onClick={onClose}>閉じる</button>
      </div>
      <section className="document-dialog-content" tabIndex={0} aria-label="文書の内容">
        <DocumentView document={selected} />
      </section>
    </dialog>,
    document.body,
  )
}

export function DocumentDialogButton({ document, disabled }: DocumentDialogButtonProps) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <button type="button" className="theater-button" aria-haspopup="dialog" disabled={disabled}
        onClick={() => setOpen(true)}>
        {documentKindLabels[document.kind]}（第{document.version}版）
      </button>
      {open && <DocumentDialog document={document} onClose={() => setOpen(false)} />}
    </>
  )
}
