import '../../styles/tag-field.css'

export interface TagChip {
  key: string
  label: string
}

export interface TagFieldProps {
  id: string
  label: string
  chips: TagChip[]
  inputValue: string
  placeholder: string
  suggestions: TagChip[]
  onInputChange: (value: string) => void
  onSelectSuggestion: (key: string) => void
  onRemoveChip: (key: string) => void
  onCommitFreeText?: () => void
}

export const MAX_TAG_SUGGESTIONS = 8

// タグ（チップ + クローズボタン + フリーテキスト入力）形式の編集フィールド
export const TagField = ({
  id,
  label,
  chips,
  inputValue,
  placeholder,
  suggestions,
  onInputChange,
  onSelectSuggestion,
  onRemoveChip,
  onCommitFreeText,
}: TagFieldProps) => (
  <div className="tag-field">
    <label htmlFor={id}>{label}</label>
    <div className="tag-field-box">
      {chips.map((chip) => (
        <span key={chip.key} className="tag-field-chip">
          {chip.label}
          <button
            type="button"
            aria-label={`${chip.label} を削除`}
            onClick={() => onRemoveChip(chip.key)}
          >
            <span className="material-symbols-outlined">close</span>
          </button>
        </span>
      ))}
      <div className="tag-field-input-wrap">
        <input
          id={id}
          type="text"
          value={inputValue}
          placeholder={placeholder}
          autoComplete="off"
          onChange={(e) => onInputChange(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && onCommitFreeText) {
              e.preventDefault()
              onCommitFreeText()
            }
          }}
        />
        {inputValue.trim() && suggestions.length > 0 ? (
          <div className="tag-field-suggestions">
            {suggestions.map((suggestion) => (
              <button
                key={suggestion.key}
                type="button"
                onClick={() => onSelectSuggestion(suggestion.key)}
              >
                {suggestion.label}
              </button>
            ))}
          </div>
        ) : null}
      </div>
    </div>
  </div>
)
