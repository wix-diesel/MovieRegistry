import { Link, useNavigate } from 'react-router-dom'

interface TagFilterHeaderProps {
  /** 表示中のタグ名。未取得の間は空文字 */
  tagName: string
  /** タグ名に続けて表示する見出し（例: 「タグの映画」） */
  heading: string
  /** タグ名が未取得のときに表示する見出し */
  fallbackHeading: string
  catalogLink: { to: string; label: string }
}

/** タグで絞り込んだ一覧ページの見出し。直前のページへ戻る導線を持つ */
export const TagFilterHeader = ({
  tagName,
  heading,
  fallbackHeading,
  catalogLink,
}: TagFilterHeaderProps) => {
  const navigate = useNavigate()

  return (
    <header className="collection-heading">
      <button type="button" className="theater-button" onClick={() => navigate(-1)}>
        <span className="material-symbols-outlined" aria-hidden="true">
          arrow_back
        </span>
        戻る
      </button>
      <h1 className="theater-title">
        {tagName ? `「${tagName}」${heading}` : fallbackHeading}
      </h1>
      <Link className="theater-button" to={catalogLink.to}>{catalogLink.label}</Link>
    </header>
  )
}
