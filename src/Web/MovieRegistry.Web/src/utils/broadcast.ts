import type { MovieBroadcast } from '../models/movieBroadcast'

const timeZone = 'Asia/Tokyo'
const dateKey = (value: string | number) => new Intl.DateTimeFormat('en-CA', {
  timeZone, year: 'numeric', month: '2-digit', day: '2-digit',
}).format(new Date(value))

export const broadcastDay = (value: string) => new Intl.DateTimeFormat('ja-JP', {
  timeZone, month: 'numeric', day: 'numeric', weekday: 'short',
}).format(new Date(value))

export const broadcastDate = (value: string) => new Intl.DateTimeFormat('ja-JP', {
  timeZone, year: 'numeric', month: 'numeric', day: 'numeric',
}).format(new Date(value))

export const broadcastTime = (value: string) => new Intl.DateTimeFormat('ja-JP', {
  timeZone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
}).format(new Date(value))

export const broadcastEnd = (item: MovieBroadcast) => {
  const start = dateKey(item.startsAt)
  const end = dateKey(item.endsAt)
  if (start === end) return broadcastTime(item.endsAt)
  if (Date.parse(end) - Date.parse(start) === 86_400_000) return `翌 ${broadcastTime(item.endsAt)}`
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
    timeZone, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  }).formatToParts(new Date(value))
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find(item => item.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}T${part('hour')}:${part('minute')}`
}

export const fromJstDateTimeInput = (value: string) => new Date(`${value}:00+09:00`).toISOString()
