import { useCallback, useEffect, useRef, useState } from 'react'
import { checkImageFile } from '../constants/image'
import type { MovieImage } from '../models/movie'
import {
  deleteMovieImage,
  registerMovieExternalImage,
  updateMovieImageType,
  uploadMovieImage,
  type MovieImageRegisterResult,
} from '../services/movieService'

interface PendingImage {
  id: string
  source: File | string
  previewUrl: string
  imageType: string
}

interface MovieImageEditorOptions {
  movieId: number | null
  movieTitle: string
  isCreateMode: boolean
  isSaving: boolean
}

const registerImage = (movieId: number, source: File | string, imageType: string) =>
  typeof source === 'string'
    ? registerMovieExternalImage(movieId, source, imageType)
    : uploadMovieImage(movieId, source, imageType)

export const useMovieImageEditor = ({
  movieId,
  movieTitle,
  isCreateMode,
  isSaving,
}: MovieImageEditorOptions) => {
  const [savedImages, setSavedImages] = useState<MovieImage[]>([])
  const [pendingImages, setPendingImages] = useState<PendingImage[]>([])
  const [imageUrlInput, setImageUrlInput] = useState('')
  const [urlImageType, setUrlImageType] = useState('')
  const [uploadImageType, setUploadImageType] = useState('')
  const [galleryError, setGalleryError] = useState<string | null>(null)
  const [isAddingImageUrl, setIsAddingImageUrl] = useState(false)
  const [uploadingFileNames, setUploadingFileNames] = useState<string[]>([])
  const [deletingImageIds, setDeletingImageIds] = useState<Set<string>>(new Set())
  const [updatingImageTypeIds, setUpdatingImageTypeIds] = useState<Set<string>>(new Set())
  const nextPendingId = useRef(0)
  const objectUrls = useRef(new Set<string>())
  const isGalleryLocked = isCreateMode && isSaving

  const releaseObjectUrls = useCallback(() => {
    objectUrls.current.forEach((url) => URL.revokeObjectURL(url))
    objectUrls.current.clear()
  }, [])

  useEffect(() => releaseObjectUrls, [releaseObjectUrls])

  const clearPendingImages = useCallback(() => {
    releaseObjectUrls()
    setPendingImages([])
  }, [releaseObjectUrls])

  const resetImages = useCallback((images: MovieImage[]) => {
    setSavedImages(images)
    clearPendingImages()
  }, [clearPendingImages])

  const imageAltText = (index: number) => `${movieTitle || '映画'} の画像 ${index + 1}`
  const images: MovieImage[] = [
    ...savedImages,
    ...pendingImages.map((pending, index) => ({
      id: pending.id,
      url: pending.previewUrl,
      altText: imageAltText(savedImages.length + index),
      description: pending.imageType || null,
    })),
  ]

  const appendImage = (image: MovieImageRegisterResult) => {
    setSavedImages((prev) => [
      ...prev,
      {
        id: String(image.id),
        url: image.path,
        processingStatus: image.processingStatus,
        processingError: image.processingError,
        altText: imageAltText(prev.length),
        description: image.description,
      },
    ])
  }

  const stageImage = (source: File | string, imageType: string) => {
    const id = `pending-${nextPendingId.current++}`
    const previewUrl = typeof source === 'string' ? source : URL.createObjectURL(source)
    if (typeof source !== 'string') {
      objectUrls.current.add(previewUrl)
    }

    setPendingImages((prev) => [...prev, { id, source, previewUrl, imageType }])
  }

  const submitPendingImages = async (targetMovieId: number): Promise<boolean> => {
    const errors: string[] = []
    for (const { source, imageType } of pendingImages) {
      try {
        await registerImage(targetMovieId, source, imageType)
      } catch (error) {
        const name = typeof source === 'string' ? source : source.name
        errors.push(
          `${name}: ${error instanceof Error ? error.message : '画像の登録に失敗しました。'}`,
        )
      }
    }

    if (errors.length > 0) {
      // 部分失敗時はサーバーから画像一覧を再取得するまでプレビューを保つ
      setGalleryError(errors.join('\n'))
      return false
    }

    clearPendingImages()
    return true
  }

  const changeImageUrl = (url: string) => {
    setImageUrlInput(url)
    setGalleryError(null)
  }

  const handleAddImageUrl = async () => {
    if (isGalleryLocked || (!isCreateMode && movieId === null)) return

    const url = imageUrlInput.trim()
    if (!url) {
      setGalleryError('URL を入力してください。')
      return
    }

    try {
      new URL(url)
    } catch {
      setGalleryError('有効な URL 形式で入力してください。')
      return
    }

    setGalleryError(null)

    if (isCreateMode) {
      stageImage(url, urlImageType)
      setImageUrlInput('')
      return
    }

    if (movieId === null) return

    setIsAddingImageUrl(true)
    try {
      appendImage(await registerImage(movieId, url, urlImageType))
      setImageUrlInput('')
    } catch (error) {
      setGalleryError(
        error instanceof Error ? error.message : '画像URLの登録に失敗しました。',
      )
    } finally {
      setIsAddingImageUrl(false)
    }
  }

  const addImageFiles = async (files: File[]) => {
    if (files.length === 0 || isGalleryLocked || (!isCreateMode && movieId === null)) return

    setGalleryError(null)
    const errors: string[] = []

    for (const file of files) {
      const issue = checkImageFile(file)
      if (issue === 'unsupported-type') {
        errors.push(
          `${file.name}: 非対応のファイル形式です。jpeg/png/bmp/webp のみ対応しています。`,
        )
        continue
      }
      if (issue === 'too-large') {
        errors.push(`${file.name}: ファイルサイズが 10 MB を超えています。`)
        continue
      }

      if (isCreateMode) {
        stageImage(file, uploadImageType)
        continue
      }

      if (movieId === null) continue

      setUploadingFileNames((prev) => [...prev, file.name])
      try {
        appendImage(await registerImage(movieId, file, uploadImageType))
      } catch (error) {
        errors.push(
          `${file.name}: ${error instanceof Error ? error.message : 'アップロードに失敗しました。'}`,
        )
      } finally {
        setUploadingFileNames((prev) => {
          const index = prev.indexOf(file.name)
          if (index < 0) return prev
          return [...prev.slice(0, index), ...prev.slice(index + 1)]
        })
      }
    }

    if (errors.length > 0) {
      setGalleryError(errors.join('\n'))
    }
  }

  const handleDeleteImage = async (imageId: string) => {
    if (isGalleryLocked) return

    const pending = pendingImages.find((image) => image.id === imageId)
    if (pending) {
      if (!window.confirm('この画像を削除しますか？')) return

      if (typeof pending.source !== 'string') {
        objectUrls.current.delete(pending.previewUrl)
        URL.revokeObjectURL(pending.previewUrl)
      }
      setPendingImages((prev) => prev.filter((image) => image.id !== imageId))
      setGalleryError(null)
      return
    }

    if (movieId === null) return

    const numericId = Number(imageId)
    if (!Number.isInteger(numericId) || numericId <= 0) {
      setGalleryError('この画像は削除できません。')
      return
    }

    if (!window.confirm('この画像を削除しますか？')) return

    setGalleryError(null)
    setDeletingImageIds((prev) => new Set([...prev, imageId]))

    try {
      await deleteMovieImage(movieId, numericId)
      setSavedImages((prev) => prev.filter((image) => image.id !== imageId))
    } catch (error) {
      setGalleryError(
        error instanceof Error ? error.message : '画像の削除に失敗しました。',
      )
    } finally {
      setDeletingImageIds((prev) => {
        const next = new Set(prev)
        next.delete(imageId)
        return next
      })
    }
  }

  const handleImageTypeChange = async (imageId: string, imageType: string) => {
    if (isGalleryLocked) return

    if (pendingImages.some((image) => image.id === imageId)) {
      setPendingImages((prev) =>
        prev.map((image) => (image.id === imageId ? { ...image, imageType } : image)),
      )
      return
    }

    if (movieId === null) return

    const numericId = Number(imageId)
    if (!Number.isInteger(numericId) || numericId <= 0) return

    setGalleryError(null)
    setUpdatingImageTypeIds((prev) => new Set([...prev, imageId]))

    try {
      const result = await updateMovieImageType(movieId, numericId, imageType)
      setSavedImages((prev) =>
        prev.map((image) =>
          image.id === imageId ? { ...image, description: result.description } : image,
        ),
      )
    } catch (error) {
      setGalleryError(
        error instanceof Error ? error.message : '画像種別の更新に失敗しました。',
      )
    } finally {
      setUpdatingImageTypeIds((prev) => {
        const next = new Set(prev)
        next.delete(imageId)
        return next
      })
    }
  }

  return {
    images,
    hasPendingImages: pendingImages.length > 0,
    imageUrlInput,
    changeImageUrl,
    urlImageType,
    setUrlImageType,
    uploadImageType,
    setUploadImageType,
    galleryError,
    isGalleryLocked,
    isAddingImageUrl,
    uploadingFileNames,
    deletingImageIds,
    updatingImageTypeIds,
    resetImages,
    submitPendingImages,
    handleAddImageUrl,
    addImageFiles,
    handleDeleteImage,
    handleImageTypeChange,
  }
}
