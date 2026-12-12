import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { handleImageError } from '../../constants/image'
import type { MovieDetail, MovieSummary } from '../../models/movie'
import { getMovieCoreDetail } from '../../services/movieService'
import { getMovieBackdropImages } from '../../utils/movieImages'
import { ProcessingImage } from '../common/ProcessingImage'

export const FeaturedMovieCard = ({ movie }: { movie: MovieSummary }) => {
  const [detail, setDetail] = useState<MovieDetail | null>(null)
  const movieId = movie.id

  useEffect(() => {
    let active = true
    void getMovieCoreDetail(movieId).then(
      (result) => { if (active) setDetail(result) },
      () => { if (active) setDetail(null) },
    )
    return () => { active = false }
  }, [movieId])

  const backdrop = detail ? getMovieBackdropImages(detail.images)[0] : undefined
  const year = detail?.productionYear || movie.releasedDate.slice(0, 4)
  const runtime = detail?.runtime ?? movie.runtimeMinutes
  const directors = detail?.directorNames.join(' / ')

  return (
    <section className="top-hero">
      {backdrop || movie.mainImageUrl ? (
        <div className="top-hero-art">
          {backdrop ? (
            <ProcessingImage
              imageId={backdrop.id}
              processingStatus={backdrop.processingStatus}
              processingError={backdrop.processingError}
              src={backdrop.url}
              alt=""
              onError={handleImageError}
            />
          ) : (
            <img src={movie.mainImageUrl ?? undefined} alt="" onError={handleImageError} />
          )}
        </div>
      ) : null}
      <div className="top-hero-content">
        <p className="top-hero-label">最近の追加作品から</p>
        <h1 className="theater-title text-clamp-2" title={movie.title}>{movie.title}</h1>
        {movie.originalTitle && movie.originalTitle !== movie.title ? (
          <p className="top-hero-original text-clamp-2" title={movie.originalTitle}>{movie.originalTitle}</p>
        ) : null}
        {year || runtime || directors ? (
          <ul className="top-hero-facts">
            {year ? <li>{year}年</li> : null}
            {runtime ? <li>{runtime}分</li> : null}
            {directors ? <li>監督 {directors}</li> : null}
          </ul>
        ) : null}
        <Link className="theater-button theater-button-primary" to={`/movies/${movie.id}`}>
          作品詳細を見る <span className="material-symbols-outlined" aria-hidden="true">arrow_forward</span>
        </Link>
      </div>
    </section>
  )
}
