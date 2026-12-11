import React, { useEffect, useState } from 'react'
import type { ImgHTMLAttributes } from 'react'
import { httpClient } from '../../services/httpClient'

interface ProcessingResult {
  path: string
  processingStatus: string
  processingError?: string | null
}

interface ProcessingImageProps extends ImgHTMLAttributes<HTMLImageElement> {
  imageId: number | string
  processingStatus?: string
  processingError?: string | null
}

/** 非同期画像の準備状態を確認し、利用可能になってから表示する。 */
export function ProcessingImage({ imageId, processingStatus = 'Ready', processingError, ...props }: ProcessingImageProps) {
  const [result, setResult] = useState<(ProcessingResult & { imageId: string }) | null>(null)
  useEffect(() => {
    if (processingStatus !== 'Pending') return
    let active = true
    let timer: ReturnType<typeof setTimeout> | undefined
    const deadline = Date.now() + 30 * 60 * 1000
    const poll = async () => {
      try {
        const value = await httpClient.get<ProcessingResult>(`/images/${imageId}/processing`, true)
        if (!active) return
        setResult({ ...value, imageId: String(imageId) })
        if (value.processingStatus !== 'Pending') return
      } catch {
        // 一時的な接続失敗でも原本の再アップロードは行わない。
      }
      if (active && Date.now() < deadline) timer = setTimeout(() => void poll(), 3000)
    }
    void poll()
    return () => { active = false; if (timer) clearTimeout(timer) }
  }, [imageId, processingStatus])
  const current = processingStatus === 'Pending' && result?.imageId === String(imageId) ? result : null
  const status = current?.processingStatus ?? processingStatus
  if (status !== 'Ready') {
    return React.createElement('span', { role: 'status' }, status === 'Failed' ? (current?.processingError ?? processingError ?? '画像を変換できませんでした。') : '画像を変換中…')
  }
  return React.createElement('img', { ...props, src: current?.path ?? props.src })
}
