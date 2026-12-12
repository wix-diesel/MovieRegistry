import { describe, expect, it } from 'vitest'
import type { MovieBroadcast } from '../../src/models/movieBroadcast'
import { broadcastEnd, broadcastTime, fromJstDateTimeInput, safeProgramUrl, toJstDateTimeInput } from '../../src/utils/broadcast'

const airing: MovieBroadcast = {
  id: 1, movieId: 7, band: 'CS', channelName: '映画チャンネル', channelNumber: '227ch',
  startsAt: '2026-11-03T22:00:00+09:00', endsAt: '2026-11-04T00:30:00+09:00',
  audio: 'Subtitled', isFree: false, quality: 'HD', programUrl: 'https://example.com/program', updatedAt: '2026-11-01T00:00:00Z',
}

describe('放送日時と番組リンク', () => {
  it('UTCの放送時刻を端末の現地時間で表示する', () => {
    const date = new Date('2026-11-03T13:00:00Z')
    const hour = String(date.getHours()).padStart(2, '0')
    const minute = String(date.getMinutes()).padStart(2, '0')
    expect(broadcastTime(date.toISOString())).toBe(`${hour}:${minute}`)
  })

  it('現地時間で翌日に終わる放送に翌日を表示する', () => {
    const startsAt = new Date(2026, 10, 3, 22).toISOString()
    const endsAt = new Date(2026, 10, 4, 0, 30).toISOString()
    expect(broadcastEnd({ ...airing, startsAt, endsAt })).toBe('翌 00:30')

    const sameDayEnd = new Date(2026, 10, 3, 23, 59).toISOString()
    expect(broadcastEnd({ ...airing, startsAt, endsAt: sameDayEnd })).toBe('23:59')
  })

  it('現地時間で翌々日に終わる放送に終了日と時刻を表示する', () => {
    const startsAt = new Date(2026, 11, 31, 22).toISOString()
    const endsAt = new Date(2027, 0, 2, 0, 30).toISOString()

    expect(broadcastEnd({ ...airing, startsAt, endsAt })).toBe('1/2(土) 00:30')
  })

  it('入力と編集の日時を日本時間で往復変換する', () => {
    expect(fromJstDateTimeInput('2026-11-03T22:00')).toBe('2026-11-03T13:00:00.000Z')
    expect(toJstDateTimeInput(airing.startsAt)).toBe('2026-11-03T22:00')
  })

  it('番組リンクにはHTTPとHTTPSだけを許可し認証情報を除外する', () => {
    expect(safeProgramUrl('javascript:alert(1)')).toBeNull()
    expect(safeProgramUrl('https://user:secret@example.com/')).toBeNull()
    expect(safeProgramUrl('not a url')).toBeNull()
    expect(safeProgramUrl(airing.programUrl)).toBe(airing.programUrl)
  })
})
