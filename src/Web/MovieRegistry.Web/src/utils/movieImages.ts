import type { MovieImage } from '../models/movie'

// 数値化できないフォールバック ID は末尾に送る。
export const byMovieImageIdAscending = (a: MovieImage, b: MovieImage): number => {
  const aId = Number(a.id)
  const bId = Number(b.id)
  const aIsValid = Number.isFinite(aId)
  const bIsValid = Number.isFinite(bId)

  if (!aIsValid && !bIsValid) {
    return 0
  }

  if (!aIsValid) {
    return 1
  }

  if (!bIsValid) {
    return -1
  }

  return aId - bId
}

export const getMovieBackdropImages = (images: MovieImage[]): MovieImage[] => {
  const backdrops = images.filter((image) => image.description?.trim().toLowerCase() === 'backdrop')
  if (backdrops.length > 0) {
    return backdrops.sort(byMovieImageIdAscending)
  }

  return images
    .filter((image) => image.description?.trim().toLowerCase() !== 'poster')
    .sort(byMovieImageIdAscending)
}
