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

export interface MovieBroadcastImportItem extends MovieBroadcastInput {
  movieId: number
}

export interface MovieBroadcastImportResult {
  importedCount: number
  skippedCount: number
}

