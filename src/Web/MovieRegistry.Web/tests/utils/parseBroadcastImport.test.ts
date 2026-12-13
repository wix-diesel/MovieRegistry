import { describe, expect, it } from 'vitest'
import { BROADCAST_IMPORT_EXAMPLE, parseBroadcastImport } from '../../src/utils/parseBroadcastImport'

const row = { movieId: 123, band: 'BS', channelName: '映画局', startsAt: '2026-12-01T21:00:00+09:00', endsAt: '2026-12-01T23:00:00+09:00' }
const parse = (patch: Record<string, unknown>) => parseBroadcastImport(JSON.stringify({ items: [{ ...row, ...patch }] }))

describe('放送予定JSON', () => {
  it('映画IDと日時を保持し、省略可能な項目に未確認を設定する', () => {
    expect(parse({ band: ' cs ', channelName: ' 映画局 ' })[0]).toEqual({
      ...row, band: 'CS', channelName: '映画局', startsAt: '2026-12-01T12:00:00.000Z', endsAt: '2026-12-01T14:00:00.000Z',
      audio: 'Unknown', channelNumber: null, isFree: null, quality: null, programUrl: null,
    })
    expect(parseBroadcastImport(BROADCAST_IMPORT_EXAMPLE)).toEqual([expect.objectContaining({ tmdbId: 550 })])
  })

  it.each([
    { movieId: '123' }, { movieId: 0 }, { movieId: 1.5 }, { movieId: Number.MAX_SAFE_INTEGER + 1 },
    { movieId: undefined }, { tmdbId: 550 }, { movieId: undefined, tmdbId: 0 },
    { movieId: undefined, tmdbId: '550' }, { movieId: undefined, tmdbId: 1.5 },
    { band: '地上波' }, { channelName: ' ' }, { channelName: 'a'.repeat(101) },
    { startsAt: '2026-12-01T21:00:00' }, { startsAt: '2026-02-30T21:00:00+09:00' },
    { startsAt: '2026-12-01T21:00:00+14:01' }, { endsAt: row.startsAt },
    { audio: 'Japanese' }, { isFree: 'false' }, { quality: 123 },
    { programUrl: 'javascript:alert(1)' }, { programUrl: 'https://user:password@example.com' },
  ])('不正な行の位置を表示して拒否する %j', patch => {
    expect(() => parse(patch)).toThrow('1件目:')
  })

  it('構文エラー、空配列、null行、上限超過を拒否する', () => {
    expect(() => parseBroadcastImport('{')).toThrow('構文')
    expect(() => parseBroadcastImport('{"items":[]}')).toThrow('1〜500')
    expect(() => parseBroadcastImport('{"items":[null]}')).toThrow('1件目:')
    expect(() => parseBroadcastImport(JSON.stringify({ items: Array.from({ length: 501 }, () => row) }))).toThrow('1〜500')
  })
})
