import { useCallback, useEffect, useState } from 'react'
import {
  deleteMovieWishlist,
  getMovieWishlist,
  upsertMovieWishlist,
} from '../services/movieService'

export interface UseMovieWishlistResult {
  // 現在のユーザーが対象映画を Wishlist に登録済みかどうか
  isWishlisted: boolean
  // 登録状態の初期取得中かどうか
  isLoading: boolean
  // 登録・解除の保存中かどうか（連打抑止のためボタンの disabled に使用する）
  isSaving: boolean
  // 直近の操作で発生したエラーメッセージ（なければ null）
  errorMessage: string | null
  // 登録状態をトグルする（成功応答後にのみ状態を反映する）
  toggle: () => Promise<void>
}

// 映画の Wishlist 登録状態の取得とトグル操作を提供する共通フック。
// movieId が null / undefined の場合は何も取得せず、トグルも無効になる。
export const useMovieWishlist = (
  movieId: number | null | undefined,
): UseMovieWishlistResult => {
  const [isWishlisted, setIsWishlisted] = useState(false)
  const [isLoading, setIsLoading] = useState(false)
  const [isSaving, setIsSaving] = useState(false)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)

  // movieId が変わるたびに状態をリセットしてから取得し直す
  useEffect(() => {
    let cancelled = false

    void (async () => {
      setIsWishlisted(false)
      setErrorMessage(null)

      if (movieId === null || movieId === undefined) {
        return
      }

      setIsLoading(true)
      try {
        const wishlist = await getMovieWishlist(movieId)
        if (!cancelled) {
          setIsWishlisted(wishlist !== null)
        }
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(
            error instanceof Error
              ? error.message
              : 'ほしい映画の状態取得に失敗しました。',
          )
        }
      } finally {
        if (!cancelled) {
          setIsLoading(false)
        }
      }
    })()

    return () => {
      cancelled = true
    }
  }, [movieId])

  const toggle = useCallback(async () => {
    if (movieId === null || movieId === undefined || isSaving) {
      return
    }

    setIsSaving(true)
    setErrorMessage(null)

    try {
      if (isWishlisted) {
        await deleteMovieWishlist(movieId)
        setIsWishlisted(false)
      } else {
        await upsertMovieWishlist(movieId)
        setIsWishlisted(true)
      }
    } catch (error) {
      // 失敗時は状態を変えずエラーメッセージのみ表示する
      setErrorMessage(
        error instanceof Error
          ? error.message
          : 'ほしい映画の更新に失敗しました。',
      )
    } finally {
      setIsSaving(false)
    }
  }, [movieId, isSaving, isWishlisted])

  return { isWishlisted, isLoading, isSaving, errorMessage, toggle }
}
