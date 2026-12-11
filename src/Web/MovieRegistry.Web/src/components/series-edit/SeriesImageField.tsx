import type { SeriesImageType } from '../../models/series'
import { IMAGE_ACCEPT, handleImageError } from '../../constants/image'

interface SeriesImageFieldProps {
  imageType: SeriesImageType
  label: string
  currentUrl: string | null
  urlInput: string
  pendingPreviewUrl: string | null
  error: string | null
  disabled: boolean
  onUrlChange: (value: string) => void
  onSelect: (file: File) => void
  onClear: () => void
}

export const SeriesImageField = ({
  imageType,
  label,
  currentUrl,
  urlInput,
  pendingPreviewUrl,
  error,
  disabled,
  onUrlChange,
  onSelect,
  onClear,
}: SeriesImageFieldProps) => {
  const displayUrl = pendingPreviewUrl ?? currentUrl
  const id = `series-edit-${imageType}`

  return (
    <fieldset className="catalog-editor-stack" disabled={disabled}>
      <legend>{label}</legend>
      {displayUrl ? (
        <img
          className={`series-edit-image series-edit-image--${imageType}`}
          src={displayUrl}
          alt={pendingPreviewUrl ? `${label}のプレビュー` : label}
          onError={handleImageError}
        />
      ) : (
        <p className="catalog-editor-empty">画像は未登録です。</p>
      )}
      <div className="catalog-editor-field">
        <label htmlFor={`${id}-url`}>{label}のURL</label>
        <input id={`${id}-url`} type="url" placeholder="https://…" value={urlInput} onChange={(event) => onUrlChange(event.target.value)} />
      </div>
      <div className="catalog-editor-field">
        <label htmlFor={`${id}-file`}>{label}の画像ファイル</label>
        <input
          id={`${id}-file`}
          type="file"
          accept={IMAGE_ACCEPT}
          onChange={(event) => {
            const file = event.target.files?.[0]
            event.target.value = ''
            if (file) onSelect(file)
          }}
        />
      </div>
      {pendingPreviewUrl ? (
        <div>
          <button type="button" className="theater-button" onClick={onClear}>{label}のファイル選択を取り消す</button>
        </div>
      ) : null}
      {error ? <p className="catalog-editor-field-error" role="alert">{error}</p> : null}
    </fieldset>
  )
}
