interface InternalNoteEditorProps {
  value: string
  onChange: (value: string) => void
  onSave: () => void
  isSaving: boolean
  isDisabled: boolean
}

export const InternalNoteEditor = ({
  value,
  onChange,
  onSave,
  isSaving,
  isDisabled,
}: InternalNoteEditorProps) => (
  <div className="theater-panel">
    <h2 id="person-note-heading">メモ</h2>
    <div className="person-note-editor collection-field">
      <textarea
        aria-labelledby="person-note-heading"
        value={value}
        onChange={(event) => onChange(event.target.value)}
        placeholder="人物に関するメモを記録..."
      />
      <button
        type="button"
        className="theater-button theater-button-primary"
        onClick={onSave}
        disabled={isSaving || isDisabled}
      >
        {isSaving ? '保存中...' : 'メモを保存'}
      </button>
    </div>
  </div>
)
