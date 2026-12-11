import { Link } from 'react-router-dom'
import type { MovieSummary } from '../../models/movie'
import { TileScroller } from '../common/TileScroller'
import { MoviePoster } from '../main/MoviePoster'

interface RecentMoviesSectionProps {
  movies: MovieSummary[]
  loading: boolean
  error: string | null
}

export const RecentMoviesSection = ({ movies, loading, error }: RecentMoviesSectionProps) => (
  <TileScroller
    items={movies}
    renderItem={(movie) => (
      <Link to={`/movies/${movie.id}`} className="catalog-tile">
        <MoviePoster imageUrl={movie.mainImageUrl} />
        <h3 className="text-clamp-2" title={movie.title}>{movie.title}</h3>
        {movie.releasedDate ? <p>{movie.releasedDate.slice(0, 4)}</p> : null}
        {movie.originalTitle && movie.originalTitle !== movie.title ? (
          <p className="text-clamp-2" title={movie.originalTitle}>{movie.originalTitle}</p>
        ) : null}
      </Link>
    )}
    getItemKey={(movie) => movie.id}
    title="最近追加された映画"
    headerAction={<Link className="theater-section-link" to="/movies">映画一覧 <span aria-hidden="true">→</span></Link>}
    ariaLabelPrefix="最近追加された映画"
    emptyMessage="最近追加された映画はありません。"
    loadingMessage="最近追加された映画を読み込み中..."
    isLoading={loading}
    errorMessage={error}
    scrollContainerClassName="top-movie-scroller"
  />
)
