import { useEffect, useMemo, useState } from 'react'
import { useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { CatalogListPage } from '../components/main/CatalogListPage'
import { PersonCard } from '../components/main/PersonCard'
import { TagFilterHeader } from '../components/main/TagFilterHeader'
import { buildPageTitle } from '../config/appConfig'
import { useListCondition } from '../hooks/useListCondition'
import type { PersonListPageResult } from '../models/person'
import { getPersonsPage } from '../services/personService'
import { fetchTag } from '../services/tagService'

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

/** 指定したタグが付与された人物の一覧ページ */
export const TaggedPersonsPage = () => {
  const { id } = useParams()
  const { logout, accountName } = useAuth()
  const [pageData, setPageData] = useState<PersonListPageResult>(EMPTY_PAGE)
  const [tagName, setTagName] = useState('')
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

  const tagId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  useEffect(() => {
    if (tagId === null) {
      return
    }

    let cancelled = false

    void (async () => {
      setLoading(true)
      setErrorMessage(null)

      try {
        const [tag, response] = await Promise.all([
          fetchTag(tagId),
          getPersonsPage({
            page: currentPage,
            take: 50,
            queryText: appliedQueryText,
            sortSelection: sortBy,
            sortDirection,
            tagId,
          }),
        ])

        if (cancelled) {
          return
        }

        // 映画タグで人物一覧を開いた場合は結果が常に空になるため、その旨を明示する
        if (tag.kind !== 'Person') {
          setTagName(tag.name)
          setErrorMessage('このタグは人物タグではありません。')
          return
        }

        // 総ページ数を超えるページが指定された場合は検索・ソート条件を保ったまま 1 ページ目へ戻す
        if (response.totalPage > 0 && response.page > response.totalPage) {
          applyCondition({ page: 1 })
          return
        }

        setTagName(tag.name)
        setPageData(response)
        setErrorMessage(null)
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
  }, [
    applyCondition,
    appliedQueryText,
    currentPage,
    reloadToken,
    sortBy,
    sortDirection,
    tagId,
  ])

  useEffect(() => {
    document.title = buildPageTitle(tagName ? `${tagName} - People` : 'People')
  }, [tagName])

  // ID 不正時はフェッチを行わず、その場でエラー表示する
  const displayError = tagId === null ? 'タグ ID が不正です。' : errorMessage
  const displayLoading = tagId === null ? false : loading

  return (
    <CatalogListPage
      activeMenuKey="people"
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <TagFilterHeader
          tagName={tagName}
          heading="の人物"
          fallbackHeading="タグで絞り込んだ人物"
          catalogLink={{ to: '/people', label: '人物一覧' }}
        />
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
      searchInputId="tagged-persons-search-input"
      loading={displayLoading}
      errorMessage={displayError}
      statusMessage="人物一覧を読み込み中..."
      emptyMessage="このタグが付いた人物はいません。"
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
      listAriaLabel="tagged persons list"
      paginationAriaLabel="tagged persons pagination"
    />
  )
}
