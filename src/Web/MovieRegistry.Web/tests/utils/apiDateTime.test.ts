import { describe, expect, it } from 'vitest'
import { formatLocalDateTime, parseApiDateTime } from '../../src/utils/apiDateTime'

describe('APIの日時変換', () => {
  it.each([
    '2026-11-03T13:00:00.1234567',
    '2026-11-03T13:00:00.123Z',
    '2026-11-03T22:00:00.123+09:00',
    '2026-11-03T08:00:00.123-05:00',
  ])('%s を同じUTC時刻として解釈する', value => {
    expect(parseApiDateTime(value).toISOString()).toBe('2026-11-03T13:00:00.123Z')
  })

  it('UTCの日時を指定の書式で現地時間に変換する', () => {
    const date = new Date('2026-11-03T23:04:05Z')
    const options = { dateStyle: 'short', timeStyle: 'medium' } as const
    const expected = date.toLocaleString('ja-JP', options)
    expect(formatLocalDateTime('2026-11-03T23:04:05', options)).toBe(expected)
  })

  it.each([null, undefined, '', 'invalid'])('表示できない日時 %s をダッシュで表示する', value => {
    expect(formatLocalDateTime(value)).toBe('—')
  })
})
