import { useEffect, useState } from 'react'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { TagAddForm } from '../components/tag-management/TagAddForm'
import { TagDeleteConfirmDialog } from '../components/tag-management/TagDeleteConfirmDialog'
import { TagEditDialog } from '../components/tag-management/TagEditDialog'
import { TagList } from '../components/tag-management/TagList'
import type { TagItem, TagKind } from '../models/tag'
import { ApiError } from '../services/httpClient'
import { createTag, deleteTag, fetchTags, updateTag } from '../services/tagService'
import '../styles/tag-management-page.css'

// ユーザータグ（TagKind = 'User'）は本フィーチャーでは扱わないためタブを設けない
const KIND_TABS: readonly { kind: TagKind; label: string }[] = [
  { kind: 'Movie', label: '映画タグ' },
  { kind: 'Person', label: '人物タグ' },
]

export function TagManagementPage() {
  const [activeKind, setActiveKind] = useState<TagKind>('Movie')
  const [adding, setAdding] = useState(false)

  return (
    <SettingsLayout title="タグ管理" description="映画タグ・人物タグの追加、名称変更、削除ができます。" breadcrumbs={[]} narrow>
      <section className="theater-panel settings-stack">
        <h2>登録済みのタグ</h2>
        <fieldset>
          <legend>タグ種別</legend>
          <div className="settings-actions">
            {KIND_TABS.map(({ kind, label }) => (
              <button key={kind} type="button" className="theater-button"
                aria-pressed={activeKind === kind} disabled={adding} onClick={() => setActiveKind(kind)}>
                {label}
              </button>
            ))}
          </div>
        </fieldset>
        <TagManagementPanel key={activeKind} kind={activeKind} onAddingChange={setAdding} />
      </section>
    </SettingsLayout>
  )
}

interface TagManagementPanelProps {
  kind: TagKind
  onAddingChange: (adding: boolean) => void
}

function TagManagementPanel({ kind, onAddingChange }: TagManagementPanelProps) {
  const [tags, setTags] = useState<TagItem[]>([])
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [feedback, setFeedback] = useState<string | null>(null)

  const [editTarget, setEditTarget] = useState<TagItem | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<TagItem | null>(null)

  useEffect(() => {
    let active = true
    fetchTags(kind)
      .then(result => {
        if (active) setTags(result)
      })
      .catch((error: unknown) => {
        if (active) setLoadError(error instanceof ApiError ? error.message : 'タグ一覧の取得に失敗しました。')
      })
      .finally(() => {
        if (active) setLoading(false)
      })

    return () => { active = false }
  }, [kind])

  const handleAdd = async (name: string) => {
    onAddingChange(true)
    try {
      const created = await createTag(name, kind)
      setTags((prev) => [...prev, created].sort((a, b) => a.name.localeCompare(b.name)))
      setFeedback('タグを追加しました。')
    } finally {
      onAddingChange(false)
    }
  }

  const handleUpdate = async (name: string) => {
    if (!editTarget) return
    const updated = await updateTag(editTarget.id, name)
    // PUT のレスポンスは assignmentCount が常に 0 のため、一覧行の件数は上書きせず名称のみ差し替える
    setTags((prev) =>
      prev
        .map((tag) => (tag.id === updated.id ? { ...tag, name: updated.name } : tag))
        .sort((a, b) => a.name.localeCompare(b.name)),
    )
    setEditTarget(null)
    setFeedback('タグ名を変更しました。')
  }

  const handleDelete = async () => {
    if (!deleteTarget) return
    await deleteTag(deleteTarget.id)
    setTags((prev) => prev.filter((tag) => tag.id !== deleteTarget.id))
    setDeleteTarget(null)
    setFeedback('タグを削除しました。')
  }

  return (
    <>
      <TagAddForm onAdd={handleAdd} disabled={loading} />

      {feedback ? <p role="status" className="settings-notice settings-success">{feedback}</p> : null}

      <TagList
        kind={kind}
        tags={tags}
        loading={loading}
        loadError={loadError}
        onEdit={tag => {
          setFeedback(null)
          setEditTarget(tag)
        }}
        onDelete={tag => {
          setFeedback(null)
          setDeleteTarget(tag)
        }}
      />

      {editTarget ? (
        <TagEditDialog tag={editTarget} onClose={() => setEditTarget(null)} onSubmit={handleUpdate} />
      ) : null}
      {deleteTarget ? (
        <TagDeleteConfirmDialog
          tag={deleteTarget}
          onClose={() => setDeleteTarget(null)}
          onConfirm={handleDelete}
        />
      ) : null}
    </>
  )
}
