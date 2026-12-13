export type BroadcastBand = 'BS' | 'CS'
export type BroadcastAudio = 'Unknown' | 'Subtitled' | 'Dubbed' | 'Original'

export interface MovieBroadcastInput {
  band: BroadcastBand
  channelName: string
  channelNumber: string | null
  startsAt: string
  endsAt: string
  audio: BroadcastAudio
  isFree: boolean | null
  quality: string | null
  programUrl: string | null
}

export interface MovieBroadcast extends MovieBroadcastInput {
  id: number
  movieId: number
  updatedAt: string
}

export interface MovieBroadcastList {
  items: MovieBroadcast[]
  from: string
  until: string
}

export type MovieBroadcastImportItem = MovieBroadcastInput & (
  | { movieId: number; tmdbId?: never }
  | { tmdbId: number; movieId?: never }
  | { title: string; movieId?: never; tmdbId?: never }
) & { title?: string; productionYear?: number }


export interface BroadcastImportRequest {
  items: MovieBroadcastImportItem[]
  source?: string
  registerMissingMovies: boolean
  registerWithoutTmdb: boolean
}

export interface BroadcastImportReceipt extends Omit<BroadcastImportRequest, 'items' | 'source'> {
  source: string
  inputCount: number
}

export interface BroadcastImportRow {
  lineNumber: number
  input: MovieBroadcastImportItem
  title: string | null
  status: 'Success' | 'Skipped' | 'Failure'
  reason: string | null
  movieSource: 'TMDB' | 'JSON' | null
}

export interface BroadcastImportPreview {
  rows: BroadcastImportRow[]
  movies: { title: string }[]
}
