import type { ReactNode } from 'react'
import { handleImageError } from '../../constants/image'

interface MoviePosterProps {
  imageUrl: string | null
  className?: string
  children?: ReactNode
}

export const MoviePoster = ({ imageUrl, className, children }: MoviePosterProps) => (
  <div
    className={className ? `catalog-tile-poster movie-poster ${className}` : 'catalog-tile-poster movie-poster'}
    title={imageUrl ? undefined : '画像未登録'}
  >
    {imageUrl ? (
      <img src={imageUrl} alt="" loading="lazy" onError={handleImageError} />
    ) : (
      <span className="material-symbols-outlined" aria-hidden="true">theaters</span>
    )}
    {children}
  </div>
)
