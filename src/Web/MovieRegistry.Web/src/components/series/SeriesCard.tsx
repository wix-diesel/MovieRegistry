import type { SeriesListItem } from '../../models/series'
import { Link } from 'react-router-dom'
import { handleImageError } from '../../constants/image'

interface SeriesCardProps {
  item: SeriesListItem
}

export const SeriesCard = ({ item }: SeriesCardProps) => (
  <Link className="catalog-tile" to={`/series/${item.id}`}>
    <div className="catalog-tile-poster movie-poster" title={item.thumbnailUrl ? undefined : '画像未登録'}>
      {item.thumbnailUrl ? (
        <img src={item.thumbnailUrl} alt="" loading="lazy" onError={handleImageError} />
      ) : (
        <span className="material-symbols-outlined" aria-hidden="true">collections</span>
      )}
    </div>
    <h3 className="text-clamp-2" title={item.name}>{item.name}</h3>
  </Link>
)
