export interface TestUser {
  id: string
  role: 'User' | 'Writer' | 'Admin' | 'None'
  name: string
}

export interface TestIdentity extends TestUser {
  scenarioId: string
}

export interface Scenario {
  scenarioId: string
  users: Record<'reader' | 'other' | 'writer' | 'admin' | 'newUser' | 'noRole', TestUser>
  movieId: number
  secondMovieId: number
  personId: number
  seriesId: number
  tagId: number
}
