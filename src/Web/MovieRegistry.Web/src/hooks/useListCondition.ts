import { useCallback, useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'

/** URL クエリで保持する一覧の表示条件 */
export interface ListCondition {
  queryText: string
  sortBy: string
  sortDirection: 'asc' | 'desc'
  page: number
}

interface UseListConditionOptions {
  /** 選択可能なソート項目。URL の値がここに無ければ既定値へフォールバックする */
  sortOptions: readonly { value: string }[]
  defaultSortBy: string
  defaultSortDirection?: 'asc' | 'desc'
  /** 入力欄の内容を URL へ自動反映するまでの待ち時間（ms）。省略時は自動反映しない */
  debounceMs?: number
}

interface UseListConditionResult {
  condition: ListCondition
  /** 入力欄に表示する検索語 */
  inputText: string
  setInputText: (value: string) => void
  /** 条件を部分更新して URL へ反映する */
  applyCondition: (patch: Partial<ListCondition>) => void
  /** 入力欄の内容を検索条件として確定する */
  submitQueryText: () => void
}

/**
 * 一覧ページの検索・ソート・ページ条件を URL クエリで保持する。
 * 詳細ページから戻った際に条件を維持するため、状態の正は常に URL 側に置く。
 */
export const useListCondition = ({
  sortOptions,
  defaultSortBy,
  defaultSortDirection = 'desc',
  debounceMs,
}: UseListConditionOptions): UseListConditionResult => {
  const [searchParams, setSearchParams] = useSearchParams()

  // URL クエリから表示条件を復元する（未指定・不正値は既定値へフォールバック）
  const parseCondition = useCallback(
    (params: URLSearchParams): ListCondition => {
      const sortByParam = params.get('sort') ?? ''
      const pageParam = Number(params.get('page'))

      return {
        queryText: params.get('q')?.trim() ?? '',
        sortBy: sortOptions.some((option) => option.value === sortByParam)
          ? sortByParam
          : defaultSortBy,
        sortDirection: params.get('dir') === 'asc' ? 'asc' : defaultSortDirection,
        page: Number.isInteger(pageParam) && pageParam >= 1 ? pageParam : 1,
      }
    },
    [defaultSortBy, defaultSortDirection, sortOptions],
  )

  // 表示条件を URL クエリへ変換する（既定値は URL に残さない）
  const buildConditionParams = useCallback(
    (target: ListCondition): URLSearchParams => {
      const params = new URLSearchParams()

      if (target.queryText) {
        params.set('q', target.queryText)
      }
      if (target.sortBy !== defaultSortBy) {
        params.set('sort', target.sortBy)
      }
      if (target.sortDirection !== defaultSortDirection) {
        params.set('dir', target.sortDirection)
      }
      if (target.page > 1) {
        params.set('page', String(target.page))
      }

      return params
    },
    [defaultSortBy, defaultSortDirection],
  )

  const condition = useMemo(
    () => parseCondition(searchParams),
    [parseCondition, searchParams],
  )
  const { queryText: appliedQueryText, sortBy, sortDirection } = condition

  const [inputText, setInputText] = useState(appliedQueryText)
  const [syncedQueryText, setSyncedQueryText] = useState(appliedQueryText)
  // 自分が URL に書いた検索語。外部要因による URL 変化と区別する
  const [pushedQueryText, setPushedQueryText] = useState(appliedQueryText)

  // 同一ページへのクエリなし遷移（メニューバーのリンクなど）で URL 側の検索語が
  // 変わった場合に入力欄を追従させる。useEffect 内の setState は
  // react-hooks/set-state-in-effect で禁止されているため、React 公式の
  // 「props 変化に応じてレンダー中に state を調整する」手法を使う。
  // 比較でガードしているため追加のレンダーは1回で収束する。
  if (syncedQueryText !== appliedQueryText) {
    setSyncedQueryText(appliedQueryText)
    // 自分のデバウンス反映による変化では入力途中の文字を巻き戻さない
    if (appliedQueryText !== pushedQueryText) {
      setInputText(appliedQueryText)
    }
  }

  // 条件変更で履歴が増えないように置き換えで反映する
  const applyCondition = useCallback(
    (patch: Partial<ListCondition>) => {
      setSearchParams(buildConditionParams({ ...condition, ...patch }), { replace: true })
    },
    [buildConditionParams, condition, setSearchParams],
  )

  const submitQueryText = useCallback(() => {
    const trimmed = inputText.trim()
    setPushedQueryText(trimmed)
    setSearchParams(
      buildConditionParams({ queryText: trimmed, sortBy, sortDirection, page: 1 }),
      { replace: true },
    )
  }, [buildConditionParams, inputText, setSearchParams, sortBy, sortDirection])

  // 入力から一定時間待ってから検索条件（URL）へ反映する
  useEffect(() => {
    if (debounceMs === undefined) {
      return
    }

    const trimmed = inputText.trim()
    if (trimmed === appliedQueryText) {
      return
    }

    const timer = setTimeout(() => {
      setPushedQueryText(trimmed)
      setSearchParams(
        buildConditionParams({ queryText: trimmed, sortBy, sortDirection, page: 1 }),
        { replace: true },
      )
    }, debounceMs)

    return () => clearTimeout(timer)
  }, [
    appliedQueryText,
    buildConditionParams,
    debounceMs,
    inputText,
    setSearchParams,
    sortBy,
    sortDirection,
  ])

  return { condition, inputText, setInputText, applyCondition, submitQueryText }
}
