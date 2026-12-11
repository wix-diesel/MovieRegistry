import { Link } from 'react-router-dom'

interface CatalogEditorHeaderProps {
  title: string
  listPath: string
  listLabel: string
  entity?: { name: string; path: string }
}

export const CatalogEditorHeader = ({ title, listPath, listLabel, entity }: CatalogEditorHeaderProps) => (
  <header className="catalog-editor-header">
    <nav className="collection-breadcrumbs" aria-label="パンくずリスト">
      <Link to={listPath}>{listLabel}</Link>
      {entity ? <Link to={entity.path}>{entity.name}</Link> : null}
      <span aria-current="page">{title}</span>
    </nav>
    <h1 className="theater-title">{title}</h1>
    {entity ? <p>{entity.name}</p> : null}
  </header>
)
