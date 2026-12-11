/* eslint-disable react-refresh/only-export-components */
import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import type { PropsWithChildren } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { announcementStorageKey, announcementsBase, fetchAnnouncementIndex, readAnnouncementIds, writeAnnouncementIds } from './content'
import { publishedAnnouncements } from './indexData'
import type { Announcement } from './indexData'

type IndexState =
  | { status: 'disabled' | 'loading' | 'error' }
  | { status: 'ready'; items: readonly Announcement[] }

interface AnnouncementContextValue {
  index: IndexState
  published: readonly Announcement[]
  read: ReadonlySet<string>
  refresh: (force?: boolean) => void
  markRead: (id: string) => void
}

const AnnouncementContext = createContext<AnnouncementContextValue>({
  index: { status: 'disabled' }, published: [], read: new Set(),
  refresh: () => {}, markRead: () => {},
})

const cacheTime = 5 * 60 * 1000

function AnnouncementSession({ userId, children }: PropsWithChildren<{ userId: string | null }>) {
  const enabled = Boolean(userId && announcementsBase)
  const key = userId ? announcementStorageKey(userId) : null
  const [read, setRead] = useState(() => key ? readAnnouncementIds(key) : new Set<string>())
  const [index, setIndex] = useState<IndexState>({ status: enabled ? 'loading' : 'disabled' })
  const [now, setNow] = useState(Date.now)
  const request = useRef<AbortController | null>(null)
  const lastAttempt = useRef<number | null>(null)

  const markRead = useCallback((id: string) => {
    setRead(previous => previous.has(id) ? previous : new Set([...previous, id]))
  }, [])

  useEffect(() => {
    if (key && read.size) writeAnnouncementIds(key, new Set([...readAnnouncementIds(key), ...read]))
  }, [key, read])

  const refresh = useCallback((force = false) => {
    if (!enabled) return
    const time = Date.now()
    setNow(time)
    if (request.current || (!force && lastAttempt.current !== null && time - lastAttempt.current < cacheTime)) return

    const controller = new AbortController()
    request.current = controller
    lastAttempt.current = time
    setIndex(previous => previous.status === 'ready' && !force ? previous : { status: 'loading' })
    void fetchAnnouncementIndex(controller.signal).then(items => {
      if (!controller.signal.aborted) {
        setNow(Date.now())
        setIndex({ status: 'ready', items })
      }
    }).catch(() => {
      if (!controller.signal.aborted) {
        setIndex({ status: 'error' })
      }
    }).finally(() => {
      if (request.current === controller) request.current = null
    })
  }, [enabled])

  useEffect(() => {
    const initial = window.setTimeout(() => refresh(), 0)
    const onFocus = () => refresh()
    window.addEventListener('focus', onFocus)
    return () => {
      window.clearTimeout(initial)
      window.removeEventListener('focus', onFocus)
      request.current?.abort()
      request.current = null
      lastAttempt.current = null
    }
  }, [refresh])

  const published = index.status === 'ready' ? publishedAnnouncements(index.items, now) : []
  return <AnnouncementContext.Provider value={{ index, published, read, refresh, markRead }}>
    {children}
  </AnnouncementContext.Provider>
}

export function AnnouncementProvider({ children }: PropsWithChildren) {
  const { isAuthenticated, isLoading, reauthenticationRequired, appUserId } = useAuth()
  const userId = isAuthenticated && !isLoading && !reauthenticationRequired ? appUserId : null
  return <AnnouncementSession key={userId} userId={userId}>{children}</AnnouncementSession>
}

export const useAnnouncements = () => useContext(AnnouncementContext)
