import type { MovieSummary } from '../models/movie'
import type { PersonSummary } from '../models/person'
import { getRecentMovies } from './movieService'
import { getRecentPeople } from './personService'
import { getHomeFeedSnapshot } from './snapshotService'

export interface HomeFeed {
  recentMovies: MovieSummary[]
  recentPeople: PersonSummary[]
  source: 'snapshot' | 'api'
}

export const getHomeFeed = async (
  isAuthenticated: boolean,
): Promise<HomeFeed> => {
  if (!isAuthenticated) {
    const snapshot = await getHomeFeedSnapshot()
    return {
      recentMovies: snapshot.recentMovies.slice(0, 10),
      recentPeople: snapshot.recentPeople.slice(0, 10),
      source: 'snapshot',
    }
  }

  const [movies, people] = await Promise.all([getRecentMovies(), getRecentPeople()])
  return {
    recentMovies: movies,
    recentPeople: people,
    source: 'api',
  }
}
