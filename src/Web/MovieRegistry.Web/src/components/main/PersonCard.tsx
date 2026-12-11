import { Link } from 'react-router-dom'
import { handleImageError } from '../../constants/image'

interface PersonCardProps {
  name: string
  subtitle?: string
  imageUrl: string | null
  linkTo?: string
  reviewScore?: number | null
}

export const PersonCard = ({ name, subtitle, imageUrl, linkTo, reviewScore }: PersonCardProps) => {
  const content = (
    <>
      <div className="catalog-tile-poster" title={imageUrl ? undefined : '画像未登録'}>
        {imageUrl ? (
          <img src={imageUrl} alt="" loading="lazy" onError={handleImageError} />
        ) : (
          <span className="material-symbols-outlined" aria-hidden="true">person</span>
        )}
        {typeof reviewScore === 'number' && (
          <span className="movies-card-score" aria-label="評価">
            {Number.isInteger(reviewScore) ? reviewScore : reviewScore.toFixed(1)}
          </span>
        )}
      </div>
      <h3 className="text-clamp-2" title={name}>{name}</h3>
      {subtitle ? <p className="text-clamp-2" title={subtitle}>{subtitle}</p> : null}
    </>
  )

  const className = 'catalog-tile catalog-person-tile'
  return linkTo
    ? <Link to={linkTo} className={className}>{content}</Link>
    : <article className={className}>{content}</article>
}
