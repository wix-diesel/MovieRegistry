import { useId } from 'react'
import type { MovieListItem } from '../../models/movie'
import { Link } from 'react-router-dom'
import { MoviePoster } from './MoviePoster'
import '../../styles/movies-page.css'

interface MovieListCardProps {
  item: MovieListItem
  detailPath: string
  creditLabel?: string
  showOwnershipStatus?: boolean
  showReviewScore?: boolean
  collectionStatus?: 'owned' | 'wishlist'
}

export const MovieListCard = ({
  item,
  detailPath,
  creditLabel,
  showOwnershipStatus = false,
  showReviewScore = true,
  collectionStatus,
}: MovieListCardProps) => {
  const creditId = useId()

  return (
    <Link
      className="movies-card-link"
      to={detailPath}
      aria-label={`movie ${item.title}`}
      aria-describedby={creditLabel ? creditId : undefined}
    >
      <article className="movies-card">
        <MoviePoster imageUrl={item.thumbnailUrl} className="movies-card-poster-wrap">
          {item.owned && collectionStatus !== 'owned' ? (
            <div
              className={`movies-card-owned ${showOwnershipStatus ? 'with-label' : ''}`}
              aria-label="owned movie"
            >
              <span className="material-symbols-outlined" aria-hidden="true">check_circle</span>
              {showOwnershipStatus ? <span>Owned</span> : null}
            </div>
          ) : showOwnershipStatus ? (
            <div className="movies-card-not-owned" aria-label="not owned movie">
              Not Owned
            </div>
          ) : null}

          {showReviewScore && item.reviewScoreDisplay !== '-' ? (
            <div className="movies-card-score" aria-label="review score">
              {item.reviewScoreDisplay}
            </div>
          ) : null}
        </MoviePoster>

        <div className="movies-card-body">
          <h3 className="text-clamp-2" title={item.title}>{item.title}</h3>
          {item.originalTitle && item.originalTitle !== item.title && (
            <small className="text-clamp-2" title={item.originalTitle}>{item.originalTitle}</small>
          )}
          <p>
            <span>{item.releasedYearDisplay}</span>
            {!creditLabel && (
              <>
                <span aria-hidden="true">•</span>
                <span>{item.runtimeDisplay}</span>
              </>
            )}
            {item.tmdbScoreDisplay !== null ? (
              <>
                <span>•</span>
                <span className="movies-card-tmdb-score">TMDB {item.tmdbScoreDisplay}</span>
              </>
            ) : null}
          </p>
          {creditLabel && <small id={creditId}>{creditLabel}</small>}
          {collectionStatus && (
            <span className="collection-chip collection-chip-good">
              {collectionStatus === 'owned' ? '所有済み' : 'ほしい登録済み'}
            </span>
          )}
        </div>
      </article>
    </Link>
  )
}
