import { useEffect, useMemo, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { CatalogListPage } from '../components/main/CatalogListPage'
import { MovieListCard } from '../components/main/MovieListCard'
import { buildPageTitle } from '../config/appConfig'
import type { MovieListItem } from '../models/movie'
import type {
  PersonCastMovieCredit,
  PersonCrewMovieCredit,
} from '../models/personDetail'
import { getPersonDetail, getPersonFilmography } from '../services/personService'

type CreditType = 'cast' | 'crew'

interface PersonCreditsPageProps {
  // 出演作（cast）か制作作品（crew）かを指定する
  creditType: CreditType
}

const PAGE_SIZE = 50

const SORT_OPTIONS = [
  { value: 'release', label: '公開年' },
  { value: 'title', label: '作品名' },
]

// クレジット種別ごとの表示文言
const CREDIT_HEADINGS = { cast: '出演作品', crew: 'スタッフ作品' }

type MovieCredit = {
  item: MovieListItem
  releaseYear: number | null
  roles: Set<string>
}

// クレジットを映画一覧カード用のアイテムへ変換する
const toMovieListItem = (credit: PersonCastMovieCredit | PersonCrewMovieCredit): MovieListItem => ({
  id: credit.movieId,
  title: credit.movieTitle || 'タイトル未登録',
  originalTitle: credit.movieOriginalTitle,
  releasedYearDisplay: credit.releaseYear ? String(credit.releaseYear) : '-',
  runtimeDisplay: '-',
  thumbnailUrl: credit.movieImageUrl,
  reviewScoreDisplay:
    typeof credit.reviewScore === 'number' ? String(credit.reviewScore) : '-',
  // クレジット API は TMDB スコアを返さないため表示しない
  tmdbScoreDisplay: null,
  owned: credit.owned,
})

// 映画ごとにカードを1枚表示し、複数の役名・役職は同じカードにまとめる
const groupMovieCredits = (credits: (PersonCastMovieCredit | PersonCrewMovieCredit)[]): MovieCredit[] => {
  const movies = new Map<number, MovieCredit>()

  for (const credit of credits) {
    let movie = movies.get(credit.movieId)
    if (!movie) {
      movie = { item: toMovieListItem(credit), releaseYear: credit.releaseYear, roles: new Set() }
      movies.set(credit.movieId, movie)
    }

    const role = ('characterName' in credit ? credit.characterName : credit.job).trim()
    if (role) {
      movie.roles.add(role)
    }
  }

  return Array.from(movies.values())
}

const buildMovieDetailPath = (movieId: number): string => `/movies/${movieId}`

export const PersonCreditsPage = ({ creditType }: PersonCreditsPageProps) => {
  const { id } = useParams()
  const { logout, accountName } = useAuth()

  const [personName, setPersonName] = useState('')
  const [credits, setCredits] = useState<MovieCredit[]>([])
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [reloadToken, setReloadToken] = useState(0)

  const [inputText, setInputText] = useState('')
  const [queryText, setQueryText] = useState('')
  const [sortBy, setSortBy] = useState('release')
  const [sortDirection, setSortDirection] = useState<'asc' | 'desc'>('desc')
  const [currentPage, setCurrentPage] = useState(1)

  const personId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  const heading = CREDIT_HEADINGS[creditType]

  useEffect(() => {
    const timer = setTimeout(() => {
      setQueryText(inputText)
      setCurrentPage(1)
    }, 400)
    return () => clearTimeout(timer)
  }, [inputText])

  useEffect(() => {
    if (personId === null) {
      return
    }

    let cancelled = false

    void (async () => {
      setLoading(true)
      setErrorMessage(null)

      try {
        const [detail, filmography] = await Promise.all([
          getPersonDetail(personId),
          getPersonFilmography(personId),
        ])

        if (cancelled) {
          return
        }

        setPersonName(detail.name)
        setCredits(
          groupMovieCredits(
            creditType === 'cast' ? filmography.cast : filmography.crew,
          ),
        )
      } catch (error) {
        if (!cancelled) {
          const message =
            error instanceof Error
              ? error.message
              : '作品一覧の取得に失敗しました。再試行してください。'
          setErrorMessage(message)
        }
      } finally {
        if (!cancelled) {
          setLoading(false)
        }
      }
    })()

    return () => {
      cancelled = true
    }
  }, [personId, creditType, reloadToken])

  useEffect(() => {
    document.title = buildPageTitle(personName ? `${personName} - ${heading}` : heading)
  }, [personName, heading])

  // 検索・ソートをクライアント側で適用する
  const filteredCredits = useMemo(() => {
    const keyword = queryText.trim().toLowerCase()
    const filtered = keyword
      ? credits.filter((credit) =>
          [credit.item.title, credit.item.originalTitle, ...credit.roles]
            .some((value) => value?.toLowerCase().includes(keyword)),
        )
      : credits

    const sorted = [...filtered].sort((a, b) => {
      if (sortBy === 'title') {
        return a.item.title.localeCompare(b.item.title, 'ja')
      }
      return (a.releaseYear ?? 0) - (b.releaseYear ?? 0)
    })

    if (sortDirection === 'desc') {
      sorted.reverse()
    }

    return sorted
  }, [credits, queryText, sortBy, sortDirection])

  // ID 不正時はフェッチを行わず、その場でエラー表示する
  const displayError =
    personId === null ? '人物 ID が不正です。' : errorMessage
  const displayLoading = personId === null ? false : loading

  const totalPage = Math.max(1, Math.ceil(filteredCredits.length / PAGE_SIZE))
  const safePage = Math.min(currentPage, totalPage)
  const pagedCredits = filteredCredits.slice(
    (safePage - 1) * PAGE_SIZE,
    safePage * PAGE_SIZE,
  )

  const detailPath = personId !== null ? `/persons/${personId}` : '/people'

  return (
    <CatalogListPage
      activeMenuKey="people"
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <>
          <nav className="collection-breadcrumbs" aria-label="パンくずリスト">
            <Link to="/people">人物</Link>
            {personName && personId !== null && <Link to={detailPath}>{personName}</Link>}
            <span aria-current="page">{heading}</span>
          </nav>
          <header className="collection-heading">
            <h1 className="theater-title">{heading}</h1>
            <Link to={detailPath} className="theater-button">
              {personId !== null ? '人物詳細へ戻る' : '人物一覧へ戻る'}
            </Link>
          </header>
        </>
      }
      queryText={inputText}
      onQueryTextChange={setInputText}
      onSearchSubmit={() => {
        setQueryText(inputText)
        setCurrentPage(1)
      }}
      sortBy={sortBy}
      onSortByChange={(value) => {
        setSortBy(value)
        setCurrentPage(1)
      }}
      sortDirection={sortDirection}
      onSortDirectionChange={(value) => {
        setSortDirection(value)
        setCurrentPage(1)
      }}
      sortOptions={SORT_OPTIONS}
      searchLabel="作品を検索"
      searchPlaceholder="作品名・クレジットで検索"
      searchInputId={`person-${creditType}-search-input`}
      loading={displayLoading}
      errorMessage={displayError}
      statusMessage="作品一覧を読み込み中..."
      emptyMessage="表示できる作品がありません。"
      onRetry={() => setReloadToken((prev) => prev + 1)}
      items={pagedCredits}
      getItemKey={(credit) => credit.item.id}
      renderItem={(credit) => (
        <MovieListCard
          item={credit.item}
          detailPath={buildMovieDetailPath(credit.item.id)}
          creditLabel={Array.from(credit.roles).join(' / ') || (creditType === 'cast' ? '役名未登録' : '役職未登録')}
        />
      )}
      totalResults={filteredCredits.length}
      currentPage={safePage}
      totalPage={totalPage}
      onPageChange={(page) => setCurrentPage(page)}
      listAriaLabel={`person ${creditType} movies list`}
      paginationAriaLabel={`person ${creditType} movies pagination`}
    />
  )
}
