import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { PropsWithChildren } from 'react'
import { useLocation } from 'react-router-dom'
import { documentChecksEnabled } from '../deploymentConfig'
import { getCurrentUserDocumentStatus } from '../services/documentService'
import { bindDocumentAccess } from '../services/httpClient'
import { getRegistration } from '../services/registrationService'
import { useAuth } from './AuthProvider'
import { DocumentAccessContext } from './documentAccess'
import type { DocumentAccessState } from './documentAccess'

const maxInterval = 5 * 60 * 1000
const channelName = 'movie-registry-document-actions'
const unavailable = { kind: 'unavailable' } as const

type StatusCheck = {
  controller: AbortController
  result: Promise<DocumentAccessState>
}

export function DocumentAccessProvider({ children }: PropsWithChildren) {
  const { isAuthenticated, appUserId, claimsVersion } = useAuth()
  const { pathname, search } = useLocation()
  const route = pathname + search
  const enabled = documentChecksEnabled && isAuthenticated && Boolean(appUserId)
  const [state, setState] = useState<DocumentAccessState>({ kind: enabled ? 'checking' : 'idle' })
  const [checkedScope, setCheckedScope] = useState<{ route: string; claimsVersion: number | null } | null>(null)
  const [drafts, setDrafts] = useState(0)
  const latestScope = useRef({ route, claimsVersion })
  const requestedScope = useRef<typeof latestScope.current | null>(null)
  const paused = useRef(enabled)
  const pending = useRef<StatusCheck | null>(null)
  const channel = useRef<BroadcastChannel | null>(null)
  const effectiveAt = useRef<number | null>(null)
  const nextPollAt = useRef(0)
  const timer = useRef<number | undefined>(undefined)

  const registerDraft = useCallback(() => {
    setDrafts(count => count + 1)
    return () => setDrafts(count => count - 1)
  }, [])

  const notifyOtherTabs = useCallback(() => channel.current?.postMessage(appUserId), [appUserId])

  const recheck = useCallback((afterWrite = false): Promise<DocumentAccessState> => {
    if (!appUserId) return Promise.resolve(unavailable)
    if (pending.current && !afterWrite) return pending.current.result
    requestedScope.current = latestScope.current
    pending.current?.controller.abort()
    window.clearTimeout(timer.current)
    nextPollAt.current = performance.now() + maxInterval
    const controller = new AbortController()
    const { signal } = controller
    const check = async (): Promise<DocumentAccessState> => {
      const registration = await getRegistration(signal)
      signal.throwIfAborted()
      if (registration.status !== 'Active') return { kind: 'inactive', registration: registration.status }

      const deadline = AbortSignal.any([signal, AbortSignal.timeout(10_000)])
      const status = await getCurrentUserDocumentStatus(deadline)
      deadline.throwIfAborted()
      if (!Array.isArray(status.requiredActions) || !Array.isArray(status.documents)) return unavailable
      const serverTime = Date.parse(status.serverTime)
      const next = status.nextEffectiveAt === null ? null : Date.parse(status.nextEffectiveAt) - serverTime
      if (!Number.isFinite(serverTime) || (next !== null && !Number.isFinite(next))) return unavailable
      // 端末の時計に依存せず、サーバーが判定した残り時間を使う。
      effectiveAt.current = next === null ? null : performance.now() + Math.max(0, next)
      return { kind: 'ready', status }
    }
    const result = check().catch(() => unavailable).then(next => {
      if (!signal.aborted) {
        paused.current = next.kind !== 'ready' || next.status.requiredActions.length > 0
        if (next.kind !== 'ready') effectiveAt.current = null
        setCheckedScope(latestScope.current)
        setState(next)
      }
      return signal.aborted ? unavailable : next
    }).finally(() => {
      if (pending.current?.controller === controller) pending.current = null
    })
    pending.current = { controller, result }
    return result
  }, [appUserId])

  useLayoutEffect(() => {
    latestScope.current = { route, claimsVersion }
  }, [route, claimsVersion])

  useLayoutEffect(() => {
    if (!isAuthenticated || !appUserId) return
    const unbind = bindDocumentAccess({
      isPaused: () => paused.current,
      onBlocked: reason => {
        if (paused.current) return
        paused.current = true
        setState(reason === 'required' ? { kind: 'checking' } : unavailable)
        void recheck(true)
      },
    })
    return () => {
      unbind()
      pending.current?.controller.abort()
      pending.current = null
      requestedScope.current = null
      window.clearTimeout(timer.current)
    }
  }, [appUserId, isAuthenticated, recheck])

  const tracking = state.kind !== 'idle'
  useEffect(() => {
    if (tracking && requestedScope.current !== latestScope.current) void recheck()
  }, [tracking, route, claimsVersion, recheck])

  useEffect(() => {
    if (!appUserId || typeof BroadcastChannel === 'undefined') return
    const connection = new BroadcastChannel(channelName)
    channel.current = connection
    const onMessage = (event: MessageEvent<unknown>) => {
      if (tracking && event.data === appUserId) void recheck()
    }
    connection.addEventListener('message', onMessage)
    return () => {
      connection.close()
      channel.current = null
    }
  }, [appUserId, tracking, recheck])

  useEffect(() => {
    if (!tracking) return
    const refresh = () => {
      if (document.visibilityState !== 'visible') return
      if (!paused.current && effectiveAt.current !== null && performance.now() >= effectiveAt.current) {
        paused.current = true
        setState({ kind: 'checking' })
      }
      void recheck()
    }
    const schedule = () => {
      window.clearTimeout(timer.current)
      if (document.visibilityState !== 'visible') return
      const now = performance.now()
      const next = Math.min(effectiveAt.current ?? Infinity, nextPollAt.current || now + maxInterval)
      timer.current = window.setTimeout(refresh, Math.max(0, next - now))
    }
    const onVisibility = () => {
      window.clearTimeout(timer.current)
      refresh()
    }
    schedule()
    document.addEventListener('visibilitychange', onVisibility)
    window.addEventListener('pageshow', refresh)
    window.addEventListener('focus', refresh)
    return () => {
      window.clearTimeout(timer.current)
      document.removeEventListener('visibilitychange', onVisibility)
      window.removeEventListener('pageshow', refresh)
      window.removeEventListener('focus', refresh)
    }
  }, [tracking, state, recheck])

  const canLoadProfile = state.kind === 'idle' || (state.kind === 'ready' && state.status.requiredActions.length === 0 &&
    checkedScope?.claimsVersion === claimsVersion)
  return (
    <DocumentAccessContext.Provider value={{
      state,
      canLoadProfile,
      canEnterRoute: canLoadProfile && (!tracking || checkedScope?.route === route),
      hasDraft: drafts > 0,
      registerDraft,
      recheck,
      notifyOtherTabs,
    }}>
      {children}
    </DocumentAccessContext.Provider>
  )
}
