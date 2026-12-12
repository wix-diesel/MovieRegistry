import { Link } from 'react-router-dom'
import type { PersonCastMovieCredit, PersonCrewMovieCredit } from '../../models/personDetail'
import { MoviePoster } from './MoviePoster'

interface FilmographySectionProps {
  personId: number
  crewCredits: PersonCrewMovieCredit[]
  castCredits: PersonCastMovieCredit[]
  isLoading: boolean
  errorMessage: string | null
}

const PREVIEW_LIMIT = 10

const FilmographyPreview = ({
  title,
  credits,
  listPath,
}: {
  title: string
  credits: (PersonCastMovieCredit | PersonCrewMovieCredit)[]
  listPath: string
}) => {
  const preview = [...credits]
    .sort((a, b) => (b.releaseYear ?? 0) - (a.releaseYear ?? 0))
    .slice(0, PREVIEW_LIMIT)

  return (
    <section className="theater-panel">
      <header className="person-section-heading">
        <h2>{title}</h2>
        {preview.length > 0 && (
          <Link to={listPath} className="theater-button" aria-label={`${title}をすべて見る`}>
            すべて見る
          </Link>
        )}
      </header>

      {preview.length === 0 ? (
        <p className="collection-muted">作品がありません。</p>
      ) : (
        <table className="person-credit-table" aria-label={title}>
          <thead>
            <tr>
              <th scope="col">作品</th>
              <th scope="col">公開年</th>
              <th scope="col">クレジット</th>
            </tr>
          </thead>
          <tbody>
            {preview.map((credit, index) => {
              const role = 'characterName' in credit ? credit.characterName : credit.job
              return (
                <tr key={`${credit.movieId}-${index}`}>
                  <td>
                    <Link to={`/movies/${credit.movieId}`} className="person-credit-link">
                      <MoviePoster imageUrl={credit.movieImageUrl} />
                      <span className="text-clamp-2" title={credit.movieTitle || 'タイトル未登録'}>{credit.movieTitle || 'タイトル未登録'}</span>
                    </Link>
                  </td>
                  <td>{credit.releaseYear ?? '—'}</td>
                  <td>{role || '—'}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      )}
    </section>
  )
}

export const FilmographySection = ({
  personId,
  crewCredits,
  castCredits,
  isLoading,
  errorMessage,
}: FilmographySectionProps) => {
  if (isLoading) {
    return <p className="theater-panel collection-list-message" role="status">フィルモグラフィーを読み込み中...</p>
  }

  if (errorMessage) {
    return <p className="theater-panel collection-error" role="alert">{errorMessage}</p>
  }

  return (
    <div className="person-filmography">
      <FilmographyPreview title="スタッフ作品" credits={crewCredits} listPath={`/persons/${personId}/crew`} />
      <FilmographyPreview title="出演作品" credits={castCredits} listPath={`/persons/${personId}/cast`} />
    </div>
  )
}
