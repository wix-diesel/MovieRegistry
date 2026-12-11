interface ListSortOption {
  value: string
  label: string
}

interface ListPageControlsProps {
  queryText: string
  onQueryTextChange: (value: string) => void
  onSearchSubmit: () => void
  sortBy: string
  onSortByChange: (value: string) => void
  sortDirection: 'asc' | 'desc'
  onSortDirectionChange: (value: 'asc' | 'desc') => void
  sortOptions: ListSortOption[]
  showSortDirection?: boolean
  searchLabel?: string
  searchPlaceholder?: string
  searchInputId?: string
  controlsAriaLabel?: string
}

export const ListPageControls = ({
  queryText,
  onQueryTextChange,
  onSearchSubmit,
  sortBy,
  onSortByChange,
  sortDirection,
  onSortDirectionChange,
  sortOptions,
  showSortDirection = true,
  searchLabel = 'Search Catalog',
  searchPlaceholder = 'Title, Director, or Keyword...',
  searchInputId = 'catalog-search-input',
  controlsAriaLabel = 'catalog filter controls',
}: ListPageControlsProps) => (
  <form
    className="theater-panel collection-controls"
    role="search"
    aria-label={controlsAriaLabel}
    onSubmit={(event) => {
      event.preventDefault()
      onSearchSubmit()
    }}
  >
    <div className="movies-controls-field movies-controls-search">
      <label htmlFor={searchInputId}>{searchLabel}</label>
      <input
        id={searchInputId}
        type="search"
        value={queryText}
        onChange={(event) => onQueryTextChange(event.target.value)}
        placeholder={searchPlaceholder}
      />
    </div>

    <div className="movies-controls-field movies-controls-sortby">
      <label htmlFor={`${searchInputId}-sort`}>並び順</label>
      <select
        id={`${searchInputId}-sort`}
        value={sortBy}
        onChange={(event) => onSortByChange(event.target.value)}
      >
        {sortOptions.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </div>

    {showSortDirection ? (
      <div className="movies-controls-field movies-controls-direction">
        <span id={`${searchInputId}-direction`} className="movies-direction-label">
          表示順
        </span>
        <div
          className="collection-direction-buttons"
          role="group"
          aria-labelledby={`${searchInputId}-direction`}
        >
          <button
            type="button"
            className="theater-button"
            onClick={() => onSortDirectionChange('asc')}
            aria-pressed={sortDirection === 'asc'}
          >
            昇順
          </button>
          <button
            type="button"
            className="theater-button"
            onClick={() => onSortDirectionChange('desc')}
            aria-pressed={sortDirection === 'desc'}
          >
            降順
          </button>
        </div>
      </div>
    ) : null}
    <button className="theater-button theater-button-primary" type="submit">検索</button>
  </form>
)
