import { describe, expect, it } from 'vitest'
import { BROADCAST_CSV_EXAMPLE, parseBroadcastCsv } from '../../src/utils/parseBroadcastCsv'

describe('放送予定CSV', () => {
  it('parsesQuotedTitlesAndJapaneseTime', () => {
    const input = BROADCAST_CSV_EXAMPLE.replace('ファイト・クラブ', '"A, ""B"""')
    expect(parseBroadcastCsv(input)[0]).toMatchObject({
      title: 'A, "B"', tmdbId: 550, startsAt: '2026-12-01T12:00:00.000Z',
    })
  })

  it('importsWowowReviewWithBom', () => {
    const csv = '\uFEFF作品名,tmdbId,TMDB,チャンネル,開始日時（日本時間）,終了日時（日本時間）,備考\r\n映画,7,,WOWOWライブ,2026-12-01T21:00:00+09:00,2026-12-01T14:00Z,\r\n'
    expect(parseBroadcastCsv(csv)[0]).toMatchObject({ tmdbId: 7, band: 'BS', channelNumber: '192ch' })
  })

  it('convertsOptionalFields', () => {
    const csv = 'title,productionYear,channelName,band,isFree,startsAt,endsAt\n映画,1999,局,CS,FALSE,2026/1/1 9:00,2026/1/1 10:00'
    expect(parseBroadcastCsv(csv)[0]).toMatchObject({ productionYear: 1999, isFree: false, band: 'CS' })
  })

  it.each(['tmdbId,tmdbId\n1,2', 'title\na,b', 'title\n"abc', BROADCAST_CSV_EXAMPLE.replace('550', '1.2'),
    BROADCAST_CSV_EXAMPLE.replace('23:00', '20:00'), BROADCAST_CSV_EXAMPLE.replace('tmdbId', 'tmdbID')])('rejectsInvalidInput %s', input => {
    expect(() => parseBroadcastCsv(input)).toThrow()
  })
})

it('accepts500AndRejects501Schedules', () => {
  const [header, row] = BROADCAST_CSV_EXAMPLE.split('\n')
  const csv = [header, ...Array(500).fill(row)].join('\n')
  expect(parseBroadcastCsv(csv)).toHaveLength(500)
  expect(() => parseBroadcastCsv(csv + '\n' + row)).toThrow('500件以下')
})
