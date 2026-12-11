import type { ReactNode } from 'react'
import { useEffect, useRef, useState } from 'react'
import '../../styles/tile-scroller.css'

export interface TileScrollerProps<T> {
  items: T[]
  renderItem: (item: T, index: number) => ReactNode
  getItemKey: (item: T, index: number) => string | number
  title?: string
  subtitle?: string
  headerAction?: ReactNode
  ariaLabelPrefix?: string
  scrollAmount?: number
  className?: string
  scrollContainerClassName?: string
  emptyMessage?: string
  isLoading?: boolean
  loadingMessage?: string
  errorMessage?: string | null
  enableKeyboardNavigation?: boolean
  testId?: string
}

const scrollDurationMs = 300

const easeInOut = (progress: number) =>
  progress < 0.5
    ? 2 * progress * progress
    : -1 + (4 - 2 * progress) * progress

const clamp = (value: number, min: number, max: number) =>
  Math.min(Math.max(value, min), max)

const smoothScrollTo = (container: HTMLDivElement | null, targetLeft: number) => {
  if (!container) {
    return
  }

  const startLeft = container.scrollLeft
  const maxLeft = Math.max(container.scrollWidth - container.clientWidth, 0)
  const clampedTarget = clamp(targetLeft, 0, maxLeft)
  if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
    container.scrollLeft = clampedTarget
    return
  }

  const startTime = performance.now()

  // 300msのイージングでスクロール位置を更新する
  const step = (time: number) => {
    const elapsed = time - startTime
    const progress = Math.min(elapsed / scrollDurationMs, 1)
    const eased = easeInOut(progress)
    container.scrollLeft = startLeft + (clampedTarget - startLeft) * eased

    if (progress < 1) {
      requestAnimationFrame(step)
    }
  }

  requestAnimationFrame(step)
}

const smoothScrollBy = (container: HTMLDivElement | null, offset: number) => {
  if (!container || offset === 0) {
    return
  }

  smoothScrollTo(container, container.scrollLeft + offset)
}

export const TileScroller = <T,>({
  items,
  renderItem,
  getItemKey,
  title,
  subtitle,
  headerAction,
  ariaLabelPrefix = 'コンテンツ',
  scrollAmount,
  className,
  scrollContainerClassName,
  emptyMessage,
  isLoading = false,
  loadingMessage = '読み込み中...',
  errorMessage,
  enableKeyboardNavigation = true,
  testId,
}: TileScrollerProps<T>) => {
  const containerRef = useRef<HTMLDivElement>(null)
  const [canScrollLeft, setCanScrollLeft] = useState(false)
  const [canScrollRight, setCanScrollRight] = useState(false)
  const [isScrollable, setIsScrollable] = useState(false)

  const updateScrollState = () => {
    const container = containerRef.current
    if (!container) {
      return
    }

    const nextCanScrollLeft = container.scrollLeft > 0
    const nextCanScrollRight =
      container.scrollLeft + container.clientWidth < container.scrollWidth - 1
    const nextIsScrollable = container.scrollWidth > container.clientWidth

    setCanScrollLeft(nextCanScrollLeft)
    setCanScrollRight(nextCanScrollRight)
    setIsScrollable(nextIsScrollable)
  }

  useEffect(() => {
    const container = containerRef.current
    if (!container) {
      return
    }

    updateScrollState()

    const resizeObserver = new ResizeObserver(() => {
      updateScrollState()
    })
    resizeObserver.observe(container)

    let timeoutId: number | undefined
    const handleScroll = () => {
      window.clearTimeout(timeoutId)
      timeoutId = window.setTimeout(updateScrollState, 100)
    }

    const handleResize = () => {
      updateScrollState()
    }

    container.addEventListener('scroll', handleScroll, { passive: true })
    window.addEventListener('resize', handleResize)

    return () => {
      window.clearTimeout(timeoutId)
      resizeObserver.disconnect()
      container.removeEventListener('scroll', handleScroll)
      window.removeEventListener('resize', handleResize)
    }
  }, [items, isLoading, errorMessage])

  const handleScrollLeft = () => {
    const container = containerRef.current
    const offset = scrollAmount ?? (container?.clientWidth ?? 300) * 0.8
    smoothScrollBy(container, -offset)
  }

  const handleScrollRight = () => {
    const container = containerRef.current
    const offset = scrollAmount ?? (container?.clientWidth ?? 300) * 0.8
    smoothScrollBy(container, offset)
  }

  const handleKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (!enableKeyboardNavigation || event.target !== event.currentTarget) {
      return
    }

    switch (event.key) {
      case 'ArrowLeft':
        event.preventDefault()
        handleScrollLeft()
        break
      case 'ArrowRight':
        event.preventDefault()
        handleScrollRight()
        break
      case 'Home':
        event.preventDefault()
        smoothScrollTo(containerRef.current, 0)
        break
      case 'End':
        event.preventDefault()
        smoothScrollTo(containerRef.current, containerRef.current?.scrollWidth ?? 0)
        break
    }
  }

  const showItems = !errorMessage && !isLoading && items.length > 0
  if (!showItems && !errorMessage && !isLoading && !emptyMessage) return null

  const showScrollButtons = showItems && isScrollable
  const showHeader = Boolean(title || subtitle || headerAction || showScrollButtons)

  return (
    <section className={`tile-scroller ${className ?? ''}`} data-testid={testId}>
      {showHeader ? (
        <div className="tile-scroller-header">
          {title || subtitle ? (
            <div className="tile-scroller-header-title">
              {subtitle ? <span>{subtitle}</span> : null}
              {title ? <h2>{title}</h2> : null}
            </div>
          ) : null}
          {headerAction || showScrollButtons ? (
            <div className="tile-scroller-header-actions">
              {headerAction ? headerAction : null}
              {showScrollButtons ? (
                <div className="tile-scroller-nav">
                  <button
                    type="button"
                    className="tile-scroller-button"
                    onClick={handleScrollLeft}
                    disabled={!canScrollLeft}
                    aria-label={`${ariaLabelPrefix}を左にスクロール`}
                  >
                    <span className="material-symbols-outlined" aria-hidden="true">chevron_left</span>
                  </button>
                  <button
                    type="button"
                    className="tile-scroller-button"
                    onClick={handleScrollRight}
                    disabled={!canScrollRight}
                    aria-label={`${ariaLabelPrefix}を右にスクロール`}
                  >
                    <span className="material-symbols-outlined" aria-hidden="true">chevron_right</span>
                  </button>
                </div>
              ) : null}
            </div>
          ) : null}
        </div>
      ) : null}

      {errorMessage ? <p className="tile-scroller-error" role="alert">{errorMessage}</p> : null}
      {!errorMessage && isLoading ? <p className="tile-scroller-loading" role="status">{loadingMessage}</p> : null}
      {!errorMessage && !isLoading && !showItems ? <p className="tile-scroller-empty">{emptyMessage}</p> : null}

      {showItems ? (
        <div
          ref={containerRef}
          className={`tile-scroller-container custom-scrollbar ${scrollContainerClassName ?? ''}`}
          role="region"
          aria-label={`${ariaLabelPrefix}一覧`}
          tabIndex={enableKeyboardNavigation ? 0 : undefined}
          onKeyDown={handleKeyDown}
        >
          {items.map((item, index) => (
            <div key={getItemKey(item, index)}>{renderItem(item, index)}</div>
          ))}
        </div>
      ) : null}
    </section>
  )
}
