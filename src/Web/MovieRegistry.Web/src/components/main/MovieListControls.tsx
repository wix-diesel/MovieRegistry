interface MovieListControlsProps {
  queryText: string
  onQueryTextChange: (value: string) => void
  sortBy: string
  onSortByChange: (value: string) => void
  sortDirection: 'asc' | 'desc'
  onSortDirectionChange: (value: 'asc' | 'desc') => void
}

export const MovieListControls = ({
  queryText,
  onQueryTextChange,
  sortBy,
  onSortByChange,
  sortDirection,
  onSortDirectionChange,
}: MovieListControlsProps) => (
  <section className="movies-controls" aria-label="movies filter controls">
    <div className="movies-controls-field movies-controls-search">
      <label htmlFor="movies-search-input">Search Catalog</label>
      <input
        id="movies-search-input"
        type="text"
        value={queryText}
        onChange={(event) => onQueryTextChange(event.target.value)}
        placeholder="Title, Director, or Keyword..."
      />
    </div>

    <div className="movies-controls-field movies-controls-sortby">
      <label htmlFor="movies-sort-by">Sort By</label>
      <select
        id="movies-sort-by"
        value={sortBy}
        onChange={(event) => onSortByChange(event.target.value)}
      >
        <option value="default">Default</option>
        <option value="registration">Registration Date</option>
        <option value="release">Release Date</option>
        <option value="title">Title</option>
        <option value="score">Review Score</option>
      </select>
    </div>

    <div className="movies-controls-field movies-controls-direction">
      <label>Direction</label>
      <div className="movies-direction-buttons">
        <button
          type="button"
          className={sortDirection === 'asc' ? 'active' : ''}
          onClick={() => onSortDirectionChange('asc')}
          aria-pressed={sortDirection === 'asc'}
        >
          <span className="material-symbols-outlined">arrow_upward</span>
          Asc
        </button>
        <button
          type="button"
          className={sortDirection === 'desc' ? 'active' : ''}
          onClick={() => onSortDirectionChange('desc')}
          aria-pressed={sortDirection === 'desc'}
        >
          <span className="material-symbols-outlined">arrow_downward</span>
          Desc
        </button>
      </div>
    </div>
  </section>
)
