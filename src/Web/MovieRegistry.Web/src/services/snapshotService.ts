import type { MovieSummary } from '../models/movie'
import type { PersonSummary } from '../models/person'

export interface HomeFeedSnapshot {
  generatedAt: string
  featuredMovie: MovieSummary | null
  recentMovies: MovieSummary[]
  recentPeople: PersonSummary[]
}

let snapshotCache: HomeFeedSnapshot | null = null

export const getHomeFeedSnapshot = async (): Promise<HomeFeedSnapshot> => {
  if (snapshotCache) {
    return snapshotCache
  }

  const response = await fetch('/home-feed-snapshot.json')
  if (!response.ok) {
    throw new Error('home-feed-snapshot.json の読み込みに失敗しました。')
  }

  snapshotCache = (await response.json()) as HomeFeedSnapshot
  return snapshotCache
}
