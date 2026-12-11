import { Link } from 'react-router-dom'
import type { TagItem, TagKind } from '../../models/tag'

interface TagListProps {
  kind: TagKind
  tags: TagItem[]
  loading: boolean
  loadError: string | null
  onEdit: (tag: TagItem) => void
  onDelete: (tag: TagItem) => void
}

/** タグ一覧テーブル。各行に割り当て件数と編集・削除操作を表示する。 */
export const TagList = ({ kind, tags, loading, loadError, onEdit, onDelete }: TagListProps) => {
  if (loadError) {
    return <p className="settings-notice settings-error" role="alert">{loadError}</p>
  }

  if (loading) {
    return <p className="settings-notice" role="status">読み込み中...</p>
  }

  if (tags.length === 0) {
    return <p className="settings-notice">タグが登録されていません。</p>
  }

  return (
    <div className="settings-table-scroll" role="region" aria-label="タグ一覧" tabIndex={0}>
      <table className="settings-table">
        <thead>
          <tr>
            <th scope="col">タグ名</th>
            <th scope="col">関連データ</th>
            <th scope="col">操作</th>
          </tr>
        </thead>
        <tbody>
          {tags.map(tag => (
            <tr key={tag.id}>
              <td>{tag.name}</td>
              <td>
                <Link className="theater-section-link"
                  aria-label={`${tag.name}の関連データ ${tag.assignmentCount}件`}
                  to={`/tags/${tag.id}/${kind === 'Movie' ? 'movies' : 'persons'}`}>
                  {tag.assignmentCount}件
                </Link>
              </td>
              <td>
                <div className="settings-actions">
                  <button type="button" className="theater-button"
                    aria-label={`${tag.name} を編集`} onClick={() => onEdit(tag)}>
                    編集
                  </button>
                  <button type="button" className="theater-button settings-error"
                    aria-label={`${tag.name} を削除`} onClick={() => onDelete(tag)}>
                    削除
                  </button>
                </div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
