import { parse } from 'csv-parse/browser/esm/sync'
import { validateBroadcastItems } from './parseBroadcastImport'

export const BROADCAST_CSV_EXAMPLE = `tmdbId,title,band,channelName,channelNumber,startsAt,endsAt
550,ファイト・クラブ,BS,WOWOWシネマ,193ch,2026-12-01 21:00,2026-12-01 23:00`

const aliases = new Map([
  ['作品名', 'title'], ['チャンネル', 'channelName'],
  ['開始日時（日本時間）', 'startsAt'], ['終了日時（日本時間）', 'endsAt'],
])
const columns = new Set([
  'movieId', 'tmdbId', 'title', 'productionYear', 'band', 'channelName', 'channelNumber',
  'startsAt', 'endsAt', 'audio', 'isFree', 'quality', 'programUrl', 'TMDB', '備考',
])
const wowow = new Map([['WOWOWプライム', '191ch'], ['WOWOWライブ', '192ch'], ['WOWOWシネマ', '193ch']])

function convert(key: string, value: string) {
  if (!value) return null
  if (['movieId', 'tmdbId', 'productionYear'].includes(key) && /^\d+$/.test(value)) return Number(value)
  if (key === 'isFree') {
    switch (value.toLowerCase()) {
      case 'true': return true
      case 'false': return false
      case 'null': return null
    }
  }
  if (key === 'startsAt' || key === 'endsAt') {
    const local = /^(\d{4})[-/](\d{1,2})[-/](\d{1,2})[ T](\d{1,2}):(\d{2})(?::(\d{2}))?$/.exec(value)
    if (local) {
      const [, year, month, day, hour, minute, second = '00'] = local
      return `${year}-${month.padStart(2, '0')}-${day.padStart(2, '0')}T${hour.padStart(2, '0')}:${minute}:${second}+09:00`
    }
  }
  return value
}

export function parseBroadcastCsv(input: string) {
  let records: string[][]
  try {
    records = parse(input, { bom: true, trim: true, skip_empty_lines: true })
  } catch (error) {
    const line = error instanceof Error && 'lines' in error ? `${error.lines}行目の` : ''
    throw new Error(`CSVの${line}列数または引用符を確認してください。`, { cause: error })
  }
  const header = records.shift()?.map(name => aliases.get(name) ?? name) ?? []
  const unknown = header.find(name => !columns.has(name))
  if (unknown !== undefined) throw new Error(`CSVの列名「${unknown}」を確認してください。`)
  if (new Set(header).size !== header.length) throw new Error('CSVの列名が重複しています。')
  if (!records.length) throw new Error('CSVにヘッダーと放送予定を指定してください。')
  if (records.length > 500) throw new Error('CSVは500件以下に分割してください。')
  return validateBroadcastItems(records.map(fields => {
    const row = Object.fromEntries(header.map((key, i) => [key, convert(key, fields[i].trim())]))
    const number = typeof row.channelName === 'string' ? wowow.get(row.channelName) : undefined
    if (number && !header.includes('band')) {
      row.band = 'BS'
      row.channelNumber ??= number
    }
    return row
  }))
}
