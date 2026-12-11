import { describe, expect, it } from 'vitest'
import type { MovieBroadcast } from '../../src/models/movieBroadcast'
import { broadcastEnd, broadcastTime, fromJstDateTimeInput, safeProgramUrl, toJstDateTimeInput } from '../../src/utils/broadcast'

const airing: MovieBroadcast = {
  id: 1, movieId: 7, band: 'CS', channelName: '映画チャンネル', channelNumber: '227ch',
  startsAt: '2026-11-03T22:00:00+09:00', endsAt: '2026-11-04T00:30:00+09:00',
  audio: 'Subtitled', isFree: false, quality: 'HD', programUrl: 'https://example.com/program', updatedAt: '2026-11-01T00:00:00Z',
}

describe('放送日時と番組リンク', () => {
  it('実行環境のタイムゾーンによらず日本時間と日付またぎを表示する', () => {
    expect(broadcastTime('2026-11-03T13:00:00Z')).toBe('22:00')
    expect(broadcastEnd(airing)).toBe('翌 00:30')
    expect(broadcastEnd({ ...airing, endsAt: '2026-11-03T23:59:00+09:00' })).toBe('23:59')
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
