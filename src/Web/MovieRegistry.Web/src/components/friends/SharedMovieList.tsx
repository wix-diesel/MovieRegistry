import { useCallback, useState } from 'react'
import { MovieListCard } from '../main/MovieListCard'
import { getSharedMovies, type Friend } from '../../services/friendService'
import { useFriendData } from './useFriendData'
import '../../styles/collection.css'

interface PageProps {
  friendId: string
  page: number
  unowned: boolean
  changePage: (page: number) => void
}

function MoviePage({ friendId, page, unowned, changePage }: PageProps) {
  const read = useCallback((signal: AbortSignal) =>
    getSharedMovies(friendId, page, unowned, signal), [friendId, page, unowned])
  const { data, failed, reload } = useFriendData(read)

  if (failed) return (
    <div className="settings-actions">
      <p role="alert">共有映画を取得できませんでした。</p>
      <button className="theater-button" onClick={reload}>再試行</button>
    </div>
  )
  if (!data) return <p role="status">読み込み中…</p>
  const pages = Math.ceil(data.totalCount / data.pageSize)

  return (
    <>
      {data.items.length === 0 ? (
        <p role="status">{unowned ? '条件に合う共有映画はありません。' : '表示できる共有映画はありません。'}</p>
      ) : (
        <section className="collection-grid" aria-label="共有映画">
          {data.items.map(movie => (
            <MovieListCard
              key={movie.id}
              detailPath={`/movies/${movie.id}`}
              item={{
                id: movie.id,
                title: movie.title || 'タイトル未登録',
                originalTitle: movie.originalTitle,
                releasedYearDisplay: movie.releasedDate?.slice(0, 4) || '-',
                thumbnailUrl: movie.posterUrl,
                owned: movie.owned,
                reviewScoreDisplay: '-',
                tmdbScoreDisplay: null,
                runtimeDisplay: '-',
              }}
              creditLabel={movie.owned ? '自分も所有' : '自分は未所有'}
            />
          ))}
        </section>
      )}
      {(page > 1 || pages > 1) && (
        <nav className="settings-pagination" aria-label="共有映画のページ">
          <button className="theater-button" disabled={page <= 1} onClick={() => changePage(page - 1)}>前へ</button>
          <span>{page} / {Math.max(pages, page)} ページ</span>
          <button className="theater-button" disabled={page >= pages} onClick={() => changePage(page + 1)}>次へ</button>
        </nav>
      )}
    </>
  )
}

export function SharedMovieList({ friend }: { friend: Friend }) {
  const [page, setPage] = useState(1)
  const [unowned, setUnowned] = useState(false)
  return (
    <section className="theater-panel settings-stack">
      <div className="settings-panel-heading">
        <h2>{friend.displayName} さんの共有映画</h2>
        <button className="theater-button" aria-pressed={unowned} onClick={() => {
          setPage(1)
          setUnowned(!unowned)
        }}>自分が未所有</button>
      </div>
      <MoviePage key={`${page}-${unowned}`} friendId={friend.userId} page={page} unowned={unowned} changePage={setPage} />
    </section>
  )
}
