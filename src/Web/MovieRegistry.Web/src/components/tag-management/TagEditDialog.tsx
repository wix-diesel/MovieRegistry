import { useRef, useState } from 'react'
import type { TagItem } from '../../models/tag'
import { TagDialogError, TagDialogFooter, TagDialogShell } from './TagDialogParts'
import { useTagDialogSubmit } from './tagDialog'

interface TagEditDialogProps {
  tag: TagItem
  onClose: () => void
  /** 名称変更を実行する（失敗時は例外を throw する） */
  onSubmit: (name: string) => Promise<void>
}

/** タグ名称変更ダイアログ。種別（Kind）は変更できない。 */
export const TagEditDialog = ({ tag, onClose, onSubmit }: TagEditDialogProps) => {
  const [name, setName] = useState(tag.name)
  const nameInputRef = useRef<HTMLInputElement>(null)
  const { submitting, submitError, runSubmit } = useTagDialogSubmit('タグの更新に失敗しました。')

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault()
    void runSubmit(() => onSubmit(name))
  }

  return (
    <TagDialogShell
      titleId="tag-edit-dialog-title"
      title="タグ名を変更"
      submitting={submitting}
      initialFocusRef={nameInputRef}
      onClose={onClose}
    >
      <form className="settings-stack" onSubmit={handleSubmit}>
        <div className="settings-field">
          <TagDialogError message={submitError} />
          <label htmlFor="tag-edit-name">タグ名</label>
          <input
            ref={nameInputRef}
            id="tag-edit-name"
            type="text"
            value={name}
            onChange={(e) => setName(e.target.value)}
            disabled={submitting}
          />
        </div>
        <TagDialogFooter
          onClose={onClose}
          submitting={submitting}
          confirmLabel="変更を保存"
          submittingLabel="保存中..."
          variant="submit"
        />
      </form>
    </TagDialogShell>
  )
}
