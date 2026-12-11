import { Link } from 'react-router-dom'
import type { SeriesDetail } from '../../models/series'

interface SeriesDetailHeroProps {
  series: SeriesDetail
  canEdit: boolean
}

export const SeriesDetailHero = ({ series, canEdit }: SeriesDetailHeroProps) => {
  const imageUrl = series.backdropUrl ?? series.posterUrl

  return (
    <section className="theater-panel series-detail-hero" aria-labelledby="series-title">
      {imageUrl && (
        <img
          key={imageUrl}
          className={series.backdropUrl ? 'series-hero-image' : 'series-hero-image series-hero-poster'}
          src={imageUrl}
          alt=""
          onError={(event) => { event.currentTarget.hidden = true }}
        />
      )}
      <div className="series-hero-content">
        <p className="series-hero-count">{series.movieCount.toLocaleString('ja-JP')}作品</p>
        <h1 id="series-title" className="theater-title">{series.name}</h1>
        {series.description?.trim() && <p className="series-hero-description">{series.description}</p>}
        {canEdit && (
          <Link className="theater-button" to={`/series/${series.id}/edit`}>
            <span className="material-symbols-outlined" aria-hidden="true">edit</span>
            シリーズを編集
          </Link>
        )}
      </div>
    </section>
  )
}
