import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { WRITER_ROLES, hasAnyRole } from '../auth/roles'
import { CatalogListPage } from '../components/main/CatalogListPage'
import { PersonCard } from '../components/main/PersonCard'
import { buildPageTitle } from '../config/appConfig'
import { useListCondition } from '../hooks/useListCondition'
import type { PersonListPageResult } from '../models/person'
import { getPersonsPage } from '../services/personService'

const EMPTY_PAGE: PersonListPageResult = {
  page: 1,
  totalPage: 0,
  totalResults: 0,
  results: [],
}

const PERSON_SORT_OPTIONS = [
  { value: 'name', label: '名前' },
  { value: 'createdAt', label: '登録順' },
  { value: 'reviewScore', label: '評価' },
]

const DEFAULT_SORT_BY = 'createdAt'

const buildPersonDetailPath = (personId: number): string => `/persons/${personId}`

export const PersonsPage = () => {
  const { logout, accountName, roles } = useAuth()
  const [pageData, setPageData] = useState<PersonListPageResult>(EMPTY_PAGE)
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [reloadToken, setReloadToken] = useState(0)
  // 詳細ページから戻った際に検索・ソート条件を維持するため、表示条件は URL クエリで保持する
  const { condition, inputText, setInputText, applyCondition, submitQueryText } =
    useListCondition({
      sortOptions: PERSON_SORT_OPTIONS,
      defaultSortBy: DEFAULT_SORT_BY,
    })
  const { queryText: appliedQueryText, sortBy, sortDirection, page: currentPage } = condition

  useEffect(() => {
    document.title = buildPageTitle('People')

    let cancelled = false

    void (async () => {
      setLoading(true)
      setErrorMessage(null)

      try {
        const response = await getPersonsPage({
          page: currentPage,
          take: 50,
          queryText: appliedQueryText,
          sortSelection: sortBy,
          sortDirection,
        })

        if (!cancelled) {
          // 総ページ数を超えるページが指定された場合は検索・ソート条件を保ったまま 1 ページ目へ戻す
          if (response.totalPage > 0 && response.page > response.totalPage) {
            applyCondition({ page: 1 })
            return
          }

          setPageData(response)
          setErrorMessage(null)
        }
      } catch (error) {
        if (!cancelled) {
          const message =
            error instanceof Error
              ? error.message
              : '人物一覧の取得に失敗しました。再試行してください。'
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
  }, [applyCondition, appliedQueryText, currentPage, reloadToken, sortBy, sortDirection])

  return (
    <CatalogListPage
      activeMenuKey="people"
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <header className="collection-heading">
          <h1 className="theater-title">人物一覧</h1>
          {hasAnyRole(roles, WRITER_ROLES) && (
            <Link className="theater-button theater-button-primary" to="/persons/new">人物を登録</Link>
          )}
        </header>
      }
      queryText={inputText}
      onQueryTextChange={setInputText}
      onSearchSubmit={submitQueryText}
      sortBy={sortBy}
      onSortByChange={(value) => applyCondition({ sortBy: value, page: 1 })}
      sortDirection={sortDirection}
      onSortDirectionChange={(value) => applyCondition({ sortDirection: value, page: 1 })}
      sortOptions={PERSON_SORT_OPTIONS}
      searchLabel="人物を検索"
      searchPlaceholder="名前・英語名で検索"
      searchInputId="persons-search-input"
      loading={loading}
      errorMessage={errorMessage}
      statusMessage="人物一覧を読み込み中..."
      emptyMessage="表示できる人物がありません。"
      onRetry={() => setReloadToken((prev) => prev + 1)}
      items={pageData.results}
      getItemKey={(person) => person.id}
      renderItem={(person) => (
        <PersonCard
          name={person.name}
          subtitle={person.englishName ?? undefined}
          imageUrl={person.primaryImageUrl}
          linkTo={buildPersonDetailPath(person.id)}
          reviewScore={person.reviewScore}
        />
      )}
      totalResults={pageData.totalResults}
      currentPage={pageData.page}
      totalPage={pageData.totalPage}
      onPageChange={(page) => applyCondition({ page })}
      listAriaLabel="persons list"
      paginationAriaLabel="persons pagination"
    />
  )
}
