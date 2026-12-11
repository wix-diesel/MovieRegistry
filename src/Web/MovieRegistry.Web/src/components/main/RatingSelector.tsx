interface RatingSelectorProps {
  selectedRating: number | null
  onSelect: (rating: number) => void
  onSave: () => void
  isSaving: boolean
  isDisabled: boolean
}

const RATINGS = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]

export const RatingSelector = ({
  selectedRating,
  onSelect,
  onSave,
  isSaving,
  isDisabled,
}: RatingSelectorProps) => (
  <div className="theater-panel">
    <h2 id="person-rating-heading">マイ評価</h2>
    <div className="person-rating-grid" role="group" aria-labelledby="person-rating-heading">
      {RATINGS.map((rating) => (
        <button
          key={rating}
          type="button"
          className="theater-button"
          aria-pressed={selectedRating === rating}
          onClick={() => onSelect(rating)}
          aria-label={`評価 ${rating} を選択`}
        >
          {rating}
        </button>
      ))}
    </div>
    <button
      type="button"
      className="theater-button theater-button-primary"
      onClick={onSave}
      disabled={isSaving || isDisabled}
    >
      {isSaving ? '保存中...' : '評価を保存'}
    </button>
  </div>
)
