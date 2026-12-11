export type OwnershipIdSource = 'Registry' | 'Tmdb' | 'Imdb' | 'Mixed'

export interface OwnershipImportItem {
  inputIndex: number
  source: string
  id: string
}

export type OwnershipImportStatus =
  | 'Ready' | 'Added' | 'AlreadyOwned' | 'Duplicate' | 'NotFound' | 'Invalid' | 'Ambiguous'

export interface OwnershipImportResult extends OwnershipImportItem {
  movieId: string | null
  title: string | null
  releaseYear: number | null
  status: OwnershipImportStatus
  duplicateOf: number | null
  message: string | null
}
