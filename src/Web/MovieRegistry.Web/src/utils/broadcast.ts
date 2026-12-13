import type { MovieBroadcast } from '../models/movieBroadcast'
import { formatLocalDateTime, parseApiDateTime } from './apiDateTime'

const localCalendarDay = (value: string) => {
  const date = parseApiDateTime(value)
  return Date.UTC(date.getFullYear(), date.getMonth(), date.getDate())
}

export const broadcastDay = (value: string) => formatLocalDateTime(value, {
  month: 'numeric', day: 'numeric', weekday: 'short',
})

export const broadcastDate = (value: string) => formatLocalDateTime(value, {
  year: 'numeric', month: 'numeric', day: 'numeric',
})

export const broadcastTime = (value: string) => formatLocalDateTime(value, {
  hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})

export const broadcastEnd = (item: MovieBroadcast) => {
  const start = localCalendarDay(item.startsAt)
  const end = localCalendarDay(item.endsAt)
  if (start === end) return broadcastTime(item.endsAt)
  if (end - start === 86_400_000) return `翌 ${broadcastTime(item.endsAt)}`
  return `${broadcastDay(item.endsAt)} ${broadcastTime(item.endsAt)}`
}

export const safeProgramUrl = (value: string | null): string | null => {
  if (!value) return null
  try {
    const url = new URL(value)
    return ['https:', 'http:'].includes(url.protocol) && !url.username && !url.password ? url.href : null
  } catch { return null }
}

export const toJstDateTimeInput = (value: string) => {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Tokyo', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  }).formatToParts(new Date(value))
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find(item => item.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}T${part('hour')}:${part('minute')}`
}

export const fromJstDateTimeInput = (value: string) => new Date(`${value}:00+09:00`).toISOString()

const formatBroadcastImportDate = new Intl.DateTimeFormat('ja-JP', {
  timeZone: 'Asia/Tokyo', dateStyle: 'short', timeStyle: 'short',
})

export const broadcastImportDate = (value: string | null) => {
  if (!value) return '—'
  const date = parseApiDateTime(value)
  return Number.isNaN(date.getTime()) ? '—' : formatBroadcastImportDate.format(date)
}
