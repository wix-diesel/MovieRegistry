import type { TagItem } from '../../models/tag'
import { TagDialogError, TagDialogFooter, TagDialogShell } from './TagDialogParts'
import { useTagDialogSubmit } from './tagDialog'

interface TagDeleteConfirmDialogProps {
  tag: TagItem
  onClose: () => void
  /** 削除を実行する（失敗時は例外を throw する） */
  onConfirm: () => Promise<void>
}

/** タグ削除確認ダイアログ。解除される割り当て件数を表示する。 */
export const TagDeleteConfirmDialog = ({ tag, onClose, onConfirm }: TagDeleteConfirmDialogProps) => {
  const { submitting, submitError, runSubmit } = useTagDialogSubmit('タグの削除に失敗しました。')

  return (
    <TagDialogShell titleId="tag-delete-dialog-title" title="タグの削除を確認" submitting={submitting} onClose={onClose}>
      <div className="settings-stack">
        <TagDialogError message={submitError} />
        <p>
          <strong>{tag.name}</strong> を削除します。この操作は取り消せません。
        </p>
        <p>
          {tag.assignmentCount > 0
            ? `このタグが割り当てられている ${tag.assignmentCount} 件の割り当てが解除されます（対象の映画・人物自体は削除されません）。`
            : 'このタグはどの映画・人物にも割り当てられていません。'}
        </p>
      </div>

      <TagDialogFooter
        onClose={onClose}
        submitting={submitting}
        confirmLabel="削除する"
        submittingLabel="削除中..."
        variant="danger"
        onConfirm={() => void runSubmit(onConfirm)}
      />
    </TagDialogShell>
  )
}
