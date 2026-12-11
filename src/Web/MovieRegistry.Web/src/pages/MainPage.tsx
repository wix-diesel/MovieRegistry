import { useEffect, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { FeaturedMovieCard } from '../components/home/FeaturedMovieCard'
import { RecentMoviesSection } from '../components/home/RecentMoviesSection'
import { RecentPeopleSection } from '../components/home/RecentPeopleSection'
import { Footer } from '../components/main/Footer'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { buildPageTitle } from '../config/appConfig'
import { getRecentMovies } from '../services/movieService'
import { getRecentPeople } from '../services/personService'
import type { MovieSummary } from '../models/movie'
import type { PersonSummary } from '../models/person'
import '../styles/top-page.css'

interface RecentItems<T> {
  items: T[]
  loading: boolean
  error: string | null
}

export const MainPage = () => {
  const { logout, accountName } = useAuth()
  const [movies, setMovies] = useState<RecentItems<MovieSummary>>({ items: [], loading: true, error: null })
  const [people, setPeople] = useState<RecentItems<PersonSummary>>({ items: [], loading: true, error: null })
  const [feedVersion, setFeedVersion] = useState(0)

  useEffect(() => {
    document.title = buildPageTitle()
    let active = true

    void getRecentMovies().then(
      (items) => { if (active) setMovies({ items, loading: false, error: null }) },
      () => { if (active) setMovies({ items: [], loading: false, error: '最近追加された映画を取得できませんでした。' }) },
    )
    void getRecentPeople().then(
      (items) => { if (active) setPeople({ items, loading: false, error: null }) },
      () => { if (active) setPeople({ items: [], loading: false, error: '最近追加された人物を取得できませんでした。' }) },
    )

    return () => { active = false }
  }, [feedVersion])

  const reload = () => {
    setMovies({ ...movies, loading: true, error: null })
    setPeople({ ...people, loading: true, error: null })
    setFeedVersion((version) => version + 1)
  }

  const featured = movies.items[0]

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar activeKey="top" accountName={accountName} onLogout={logout} />

      <main id="main-content" className="theater-width top-main" tabIndex={-1}>
        {featured ? (
          <FeaturedMovieCard key={featured.id} movie={featured} />
        ) : (
          <h1 className="theater-title top-page-title">最近の追加</h1>
        )}
        <RecentMoviesSection movies={movies.items} loading={movies.loading} error={movies.error} />
        <RecentPeopleSection people={people.items} loading={people.loading} error={people.error} />
        {movies.error || people.error ? (
          <button type="button" className="theater-button" onClick={reload}>再読み込み</button>
        ) : null}
      </main>

      <Footer />
    </div>
  )
}
