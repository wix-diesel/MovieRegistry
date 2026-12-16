import type { BroadcastAudio, MovieBroadcastImportItem } from '../models/movieBroadcast'
import { safeProgramUrl } from './broadcast'

export const BROADCAST_IMPORT_EXAMPLE = JSON.stringify({
  items: [{
    tmdbId: 550, band: 'BS', channelName: 'WOWOWシネマ', channelNumber: '193ch',
    startsAt: '2026-12-01T21:00:00+09:00', endsAt: '2026-12-01T23:00:00+09:00',
    audio: 'Subtitled', isFree: false, quality: 'HD', programUrl: null,
  }],
}, null, 2)

const isPositiveId = (value: unknown): value is number =>
  typeof value === 'number' && Number.isSafeInteger(value) && value > 0

const text = (value: unknown, name: string, max: number, required = false): string | null => {
  if (value == null && !required) return null
  if (typeof value !== 'string') throw new Error(`${name}は文字列で指定してください。`)
  const result = value.trim()
  if (result.length > max || (required && !result)) throw new Error(`${name}は${required ? '1' : '0'}〜${max}文字で指定してください。`)
  return result || null
}

const dateTime = (value: unknown, name: string): string => {
  if (typeof value !== 'string') throw new Error(`${name}を指定してください。`)
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$/.exec(value)
  if (!match) throw new Error(`${name}はタイムゾーン付きの日時（例：2026-12-01T21:00:00+09:00）で指定してください。`)
  const [, year, month, day, hour, minute, second, zone] = match
  const lastDay = new Date(Date.UTC(Number(year), Number(month), 0)).getUTCDate()
  const offsetHour = zone === 'Z' ? 0 : Number(zone.slice(1, 3))
  const offsetMinute = zone === 'Z' ? 0 : Number(zone.slice(4, 6))
  if (Number(year) < 1 || Number(month) < 1 || Number(month) > 12 || Number(day) < 1 || Number(day) > lastDay
    || Number(hour) > 23 || Number(minute) > 59 || Number(second ?? 0) > 59
    || offsetHour > 14 || offsetMinute > 59 || (offsetHour === 14 && offsetMinute !== 0)
    || !Number.isFinite(Date.parse(value))) throw new Error(`${name}が不正です。`)
  return new Date(value).toISOString()
}

export const parseBroadcastImport = (json: string): MovieBroadcastImportItem[] => {
  let data: unknown
  try { data = JSON.parse(json) } catch { throw new Error('JSONの構文が不正です。') }
  const items = data && typeof data === 'object' && !Array.isArray(data) ? (data as Record<string, unknown>).items : undefined
  if (!Array.isArray(items) || items.length < 1 || items.length > 500) throw new Error('itemsに1〜500件の放送予定を指定してください。')
  return validateBroadcastItems(items)
}

export function validateBroadcastItems(items: unknown[]): MovieBroadcastImportItem[] {
  return items.map((raw: unknown, index) => {
    try {
      if (!raw || typeof raw !== 'object' || Array.isArray(raw)) throw new Error('放送予定はオブジェクトで指定してください。')
      const row = raw as Record<string, unknown>
      const { movieId, tmdbId } = row
      const title = text(row.title, 'title', 256)
      const productionYear = row.productionYear
      if (productionYear != null && (!isPositiveId(productionYear) || productionYear > 9999)) {
        throw new Error('productionYearは1〜9999の整数で指定してください。')
      }
      const movieKey = tmdbId == null && isPositiveId(movieId) ? { movieId }
        : movieId == null && isPositiveId(tmdbId) ? { tmdbId }
          : movieId == null && tmdbId == null && title ? { title } : null
      if (!movieKey) throw new Error('movieId または tmdbId のいずれか一方を正の整数で指定するか、作品名（title）を指定してください。')
      const band = typeof row.band === 'string' ? row.band.trim().toUpperCase() : ''
      if (band !== 'BS' && band !== 'CS') throw new Error('bandはBSまたはCSを指定してください。')
      const channelName = text(row.channelName, 'channelName', 100, true)!
      const startsAt = dateTime(row.startsAt, 'startsAt')
      const endsAt = dateTime(row.endsAt, 'endsAt')
      if (Date.parse(endsAt) <= Date.parse(startsAt)) throw new Error('終了日時は開始日時より後にしてください。')
      const audio = row.audio ?? 'Unknown'
      if (typeof audio !== 'string' || !['Unknown', 'Subtitled', 'Dubbed', 'Original'].includes(audio)) throw new Error('audioはUnknown、Subtitled、Dubbed、Originalのいずれかを指定してください。')
      if (row.isFree != null && typeof row.isFree !== 'boolean') throw new Error('isFreeはtrue、false、nullのいずれかを指定してください。')
      const programUrl = text(row.programUrl, 'programUrl', 2048)
      if (programUrl && !safeProgramUrl(programUrl)) throw new Error('programUrlには認証情報を含まないHTTPまたはHTTPSのURLを指定してください。')
      return {
        ...movieKey, ...(title ? { title } : {}), ...(typeof productionYear === 'number' ? { productionYear } : {}), band, channelName, startsAt, endsAt, audio: audio as BroadcastAudio,
        channelNumber: text(row.channelNumber, 'channelNumber', 16), isFree: row.isFree ?? null,
        quality: text(row.quality, 'quality', 20), programUrl,
      }
    } catch (error) {
      throw new Error(`${index + 1}件目: ${error instanceof Error ? error.message : '入力が不正です。'}`, { cause: error })
    }
  })
}
