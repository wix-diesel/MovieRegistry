interface LoginMetricEvent {
  event: 'login_flow_start' | 'login_flow_complete'
  timestamp: number
  elapsedMs?: number
}

const METRIC_STORAGE_KEY = 'moviecollector_login_metrics'
const LOGIN_START_KEY = 'moviecollector_login_start'

const getStoredEvents = (): LoginMetricEvent[] => {
  const raw = localStorage.getItem(METRIC_STORAGE_KEY)
  if (!raw) {
    return []
  }

  try {
    return JSON.parse(raw) as LoginMetricEvent[]
  } catch {
    return []
  }
}

const persistEvent = (event: LoginMetricEvent) => {
  const current = getStoredEvents()
  current.push(event)
  localStorage.setItem(METRIC_STORAGE_KEY, JSON.stringify(current.slice(-200)))
}

export const startLoginFlowMetric = () => {
  const now = Date.now()
  sessionStorage.setItem(LOGIN_START_KEY, String(now))
  persistEvent({ event: 'login_flow_start', timestamp: now })
}

export const completeLoginFlowMetric = () => {
  const now = Date.now()
  const startRaw = sessionStorage.getItem(LOGIN_START_KEY)
  const elapsedMs = startRaw ? Math.max(0, now - Number(startRaw)) : undefined
  persistEvent({ event: 'login_flow_complete', timestamp: now, elapsedMs })
}

export const readLoginMetrics = (): LoginMetricEvent[] => getStoredEvents()
