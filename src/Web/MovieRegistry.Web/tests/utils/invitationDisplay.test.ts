import { afterEach, describe, expect, it, vi } from 'vitest'
import { isCurrent } from '../../src/components/usermanagement/invitationDisplay'

describe('招待の有効期限', () => {
  afterEach(() => vi.restoreAllMocks())

  it.each([
    ['2026-11-03T23:59:59', false],
    ['2026-11-04T00:00:00', false],
    ['2026-11-04T00:00:01', true],
    ['2026-11-04T09:00:01+09:00', true],
    ['invalid', false],
    [undefined, false],
  ])('有効期限 %s をUTCの現在時刻と比較する', (expiry, expected) => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-11-04T00:00:00Z'))
    expect(isCurrent(expiry)).toBe(expected)
  })
})
