import type { ComponentProps } from 'react'
import React, { act } from 'react'
import { fireEvent, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { TileScroller } from '../../../src/components/common/TileScroller'

type TestItem = {
  id: number
  label: string
}

type ResizeObserverEntry = {
  target: Element
}

type ResizeObserverCallback = (
  entries: ResizeObserverEntry[],
  observer: ResizeObserver,
) => void

type ResizeObserver = {
  observe: (target: Element) => void
  disconnect: () => void
}

type ResizeObserverConstructor = new (
  callback: ResizeObserverCallback,
) => ResizeObserver

const resizeObserverInstances: ResizeObserverCallback[] = []

const setContainerMetrics = (
  container: HTMLElement,
  {
    scrollWidth,
    clientWidth,
    scrollLeft,
  }: { scrollWidth: number; clientWidth: number; scrollLeft: number },
) => {
  Object.defineProperty(container, 'scrollWidth', {
    value: scrollWidth,
    writable: true,
  })
  Object.defineProperty(container, 'clientWidth', {
    value: clientWidth,
    writable: true,
  })
  Object.defineProperty(container, 'scrollLeft', {
    value: scrollLeft,
    writable: true,
  })
}

const flushResizeObserver = (container: HTMLElement) => {
  const callback = resizeObserverInstances[resizeObserverInstances.length - 1]
  if (!callback) {
    return
  }

  act(() => {
    callback([{ target: container }], {} as ResizeObserver)
  })
}

const buildItems = (count: number) =>
  Array.from({ length: count }, (_, index) => ({
    id: index + 1,
    label: `Item ${index + 1}`,
  }))

const renderTileScroller = (
  overrides?: Partial<ComponentProps<typeof TileScroller<TestItem>>>,
) => {
  const items = overrides?.items ?? buildItems(3)
  return render(
    <TileScroller
      items={items}
      renderItem={(item) => <div style={{ width: item.id % 2 === 0 ? 240 : 160 }}>{item.label}</div>}
      getItemKey={(item) => item.id}
      title="Title"
      subtitle="Subtitle"
      ariaLabelPrefix="テスト"
      emptyMessage="空です"
      {...overrides}
    />,
  )
}

const getScrollContainer = () =>
  screen.getByRole('region', { name: 'テスト一覧' }) as HTMLElement

const runAnimationFrames = (times: number[]) => {
  times.forEach((time) => {
    const callback = requestAnimationFrameCallbacks.shift()
    if (callback) {
      callback(time)
    }
  })
}

let requestAnimationFrameCallbacks: FrameRequestCallback[] = []

beforeEach(() => {
  vi.restoreAllMocks()
  requestAnimationFrameCallbacks = []
  resizeObserverInstances.length = 0

  const resizeObserverMock: ResizeObserverConstructor = class {
    constructor(callback: ResizeObserverCallback) {
      resizeObserverInstances.push(callback)
    }

    observe() {}

    disconnect() {}
  }

  Object.defineProperty(globalThis, 'ResizeObserver', {
    value: resizeObserverMock,
    writable: true,
  })

  Object.defineProperty(globalThis, 'requestAnimationFrame', {
    value: (callback: FrameRequestCallback) => {
      requestAnimationFrameCallbacks.push(callback)
      return requestAnimationFrameCallbacks.length
    },
    writable: true,
  })
})

describe('TileScroller', () => {
  it('空のアイテムリストで正しくレンダリングされる', () => {
    renderTileScroller({ items: [] })
    expect(screen.getByText('空です')).toBeInTheDocument()
  })

  it('アイテムリストが正しくレンダリングされる', () => {
    const { rerender } = renderTileScroller()
    expect(screen.getByText('Item 1')).toBeInTheDocument()
    expect(screen.getByText('Item 2')).toBeInTheDocument()
    expect(screen.getByText('Item 3')).toBeInTheDocument()

    rerender(
      <TileScroller
        items={buildItems(1)}
        renderItem={(item) => <div style={{ width: 200 }}>{item.label}</div>}
        getItemKey={(item) => item.id}
        title="Title"
        subtitle="Subtitle"
        ariaLabelPrefix="テスト"
        emptyMessage="空です"
      />,
    )

    expect(screen.getByText('Item 1')).toBeInTheDocument()
    expect(screen.queryByText('Item 2')).not.toBeInTheDocument()
  })

  it('スクロールボタンが正しく表示/非表示される', () => {
    renderTileScroller()
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 200, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    expect(
      screen.queryByLabelText('テストを左にスクロール'),
    ).not.toBeInTheDocument()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    expect(screen.getByLabelText('テストを左にスクロール')).toBeInTheDocument()
    expect(screen.getByLabelText('テストを右にスクロール')).toBeInTheDocument()
  })

  it('スクロールボタンが正しく有効/無効化される', () => {
    renderTileScroller()
    const container = getScrollContainer()

    vi.useFakeTimers()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    const leftButton = screen.getByLabelText('テストを左にスクロール')
    const rightButton = screen.getByLabelText('テストを右にスクロール')

    expect(leftButton).toBeDisabled()
    expect(rightButton).toBeEnabled()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 360 })
    act(() => {
      fireEvent.scroll(container)
      vi.advanceTimersByTime(150)
    })

    expect(leftButton).toBeEnabled()
    expect(rightButton).toBeDisabled()

    vi.useRealTimers()
  })

  it('左スクロールボタンクリックで左にスクロールする', () => {
    renderTileScroller({ scrollAmount: 120 })
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 240 })
    flushResizeObserver(container)

    vi.spyOn(performance, 'now').mockReturnValue(0)

    fireEvent.click(screen.getByLabelText('テストを左にスクロール'))

    runAnimationFrames([150, 300])

    expect(container.scrollLeft).toBe(120)
  })

  it('右スクロールボタンクリックで右にスクロールする', () => {
    renderTileScroller({ scrollAmount: 120 })
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    vi.spyOn(performance, 'now').mockReturnValue(0)

    fireEvent.click(screen.getByLabelText('テストを右にスクロール'))

    runAnimationFrames([150, 300])

    expect(container.scrollLeft).toBe(120)
  })

  it('キーボードナビゲーションが正しく動作する', async () => {
    const user = userEvent.setup()
    renderTileScroller({ scrollAmount: 120 })
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    vi.spyOn(performance, 'now').mockReturnValue(0)

    container.focus()
    await user.keyboard('{ArrowRight}')

    runAnimationFrames([150, 300])

    expect(container.scrollLeft).toBe(120)
  })

  it('ローディング状態が正しく表示される', () => {
    renderTileScroller({ isLoading: true, loadingMessage: '読み込み中' })
    expect(screen.getByText('読み込み中')).toBeInTheDocument()
  })

  it('エラーメッセージが正しく表示される', () => {
    renderTileScroller({ errorMessage: 'エラー' })
    expect(screen.getByText('エラー')).toBeInTheDocument()
  })

  it('ResizeObserverがコンテンツサイズ変更を検出する', () => {
    renderTileScroller()
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 200, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    expect(screen.queryByLabelText('テストを右にスクロール')).not.toBeInTheDocument()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    expect(screen.getByLabelText('テストを右にスクロール')).toBeInTheDocument()
  })

  it('ウィンドウリサイズ時にスクロールボタン状態が更新される', () => {
    renderTileScroller()
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    expect(screen.getByLabelText('テストを右にスクロール')).toBeEnabled()

    setContainerMetrics(container, { scrollWidth: 240, clientWidth: 240, scrollLeft: 0 })
    act(() => {
      window.dispatchEvent(new Event('resize'))
    })

    expect(screen.queryByLabelText('テストを右にスクロール')).not.toBeInTheDocument()
  })

  it('スクロールアニメーションが300ms、ease-in-outで実行される', () => {
    renderTileScroller({ scrollAmount: 120 })
    const container = getScrollContainer()

    setContainerMetrics(container, { scrollWidth: 600, clientWidth: 240, scrollLeft: 0 })
    flushResizeObserver(container)

    vi.spyOn(performance, 'now').mockReturnValue(0)

    fireEvent.click(screen.getByLabelText('テストを右にスクロール'))

    runAnimationFrames([150])
    expect(container.scrollLeft).toBeCloseTo(60, 1)

    runAnimationFrames([300])
    expect(container.scrollLeft).toBe(120)
  })
})
