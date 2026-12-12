import type { MovieSummary } from '../../models/movie'

interface HeroSectionProps {
  movie: MovieSummary | null
}

export const HeroSection = ({ movie }: HeroSectionProps) => (
  <section className="hero-section">
    <h2 className="panel-title">Featured</h2>
    {movie ? (
      <div className="hero-content">
        <img
          src={movie.mainImageUrl ?? '/favicon.svg'}
          alt={movie.title}
          className="hero-image"
        />
        <div>
          <h3 className="hero-title text-clamp-2" title={movie.title}>{movie.title}</h3>
          <p className="hero-meta text-clamp-2" title={movie.originalTitle}>{movie.originalTitle}</p>
          <p className="hero-meta text-clamp-2" title={movie.originalTitle}>公開日: {movie.releasedDate}</p>
        </div>
      </div>
    ) : (
      <p className="empty">表示できる映画がありません。</p>
    )}
  </section>
)
