import React from 'react'
import { act, cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ProcessingImage } from '../../../src/components/common/ProcessingImage'
import { httpClient } from '../../../src/services/httpClient'

vi.mock('../../../src/services/httpClient', () => ({ httpClient: { get: vi.fn() } }))

afterEach(() => { cleanup(); vi.useRealTimers(); vi.resetAllMocks() })

describe('ProcessingImage', () => {
  it('変換完了後に結果の画像を表示する', async () => {
    vi.mocked(httpClient.get).mockResolvedValue({ path: '/ready.webp', processingStatus: 'Ready' })
    render(<ProcessingImage imageId={1} src="/pending.webp" processingStatus="Pending" alt="画像" />)
    const image = await screen.findByRole('img', { name: '画像' })
    expect(image.getAttribute('src')).toBe('/ready.webp')
  })

  it('変換失敗の理由を表示して画像を読み込まない', async () => {
    vi.mocked(httpClient.get).mockResolvedValue({ processingStatus: 'Failed', processingError: '画像を変換できませんでした。' })
    render(<ProcessingImage imageId={1} processingStatus="Pending" alt="画像" />)
    expect(await screen.findByText('画像を変換できませんでした。')).toBeTruthy()
    expect(screen.queryByRole('img')).toBeNull()
  })

  it('画面から消えた後は状態確認を続けない', async () => {
    vi.useFakeTimers()
    vi.mocked(httpClient.get).mockResolvedValue({ processingStatus: 'Pending' })
    const view = render(<ProcessingImage imageId={1} processingStatus="Pending" alt="画像" />)
    await act(async () => { await Promise.resolve() })
    view.unmount()
    await act(async () => { await vi.advanceTimersByTimeAsync(10_000) })
    expect(httpClient.get).toHaveBeenCalledTimes(1)
  })

  it('props が完了に変わったら過去の Pending 結果を使わずポーリングを停止する', async () => {
    vi.useFakeTimers()
    vi.mocked(httpClient.get).mockResolvedValue({ path: '/pending.webp', processingStatus: 'Pending' })
    const view = render(<ProcessingImage imageId={1} src="/pending.webp" processingStatus="Pending" alt="画像" />)
    await act(async () => { await Promise.resolve() })
    view.rerender(<ProcessingImage imageId={1} src="/ready.webp" processingStatus="Ready" alt="画像" />)
    expect(screen.getByRole('img').getAttribute('src')).toBe('/ready.webp')
    expect(screen.queryByText('画像を変換中…')).toBeNull()
    await act(async () => { await vi.advanceTimersByTimeAsync(10_000) })
    expect(httpClient.get).toHaveBeenCalledTimes(1)
  })

  it('props が失敗に変わったら過去の Pending 結果より失敗理由を優先する', async () => {
    vi.useFakeTimers()
    vi.mocked(httpClient.get).mockResolvedValue({ processingStatus: 'Pending' })
    const view = render(<ProcessingImage imageId={1} processingStatus="Pending" alt="画像" />)
    await act(async () => { await Promise.resolve() })
    view.rerender(<ProcessingImage imageId={1} processingStatus="Failed" processingError="新しい失敗理由" alt="画像" />)
    expect(screen.getByText('新しい失敗理由')).toBeTruthy()
    expect(screen.queryByRole('img')).toBeNull()
    await act(async () => { await vi.advanceTimersByTimeAsync(10_000) })
    expect(httpClient.get).toHaveBeenCalledTimes(1)
  })

  it('表示対象が変わった場合に前の画像の結果を流用しない', async () => {
    vi.mocked(httpClient.get).mockResolvedValueOnce({ path: '/one.webp', processingStatus: 'Ready' })
    const view = render(<ProcessingImage imageId={1} processingStatus="Pending" alt="画像" />)
    await screen.findByRole('img')
    vi.mocked(httpClient.get).mockImplementationOnce(() => new Promise(() => {}))
    view.rerender(<ProcessingImage imageId={2} processingStatus="Pending" alt="画像" />)
    expect(screen.queryByRole('img')).toBeNull()
    expect(screen.getByText('画像を変換中…')).toBeTruthy()
  })
})
