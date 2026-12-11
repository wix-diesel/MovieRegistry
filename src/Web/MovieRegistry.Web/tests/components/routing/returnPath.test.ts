import { describe, expect, it } from 'vitest'
import { rememberLoginReturn, safeReturnPath, takeLoginReturn } from '../../../src/components/routing/returnPath'

describe('認証後の戻り先', () => {
  it.each([
    'https://example.com/movies', '//example.com/movies', '/\\example.com/movies',
    '/movies/../settings', '/movies/%2fexample.com', '/__test/health', '/login',
    '/user-settings', '/movies?next=https://example.com', null,
  ])('許可リスト外の戻り先はトップにする (%s)', path => {
    expect(safeReturnPath(path)).toBe('/top')
  })

  it('許可パスをリダイレクト後に一度だけ取り出す', () => {
    rememberLoginReturn('/movies/12/edit')
    expect(takeLoginReturn()).toBe('/movies/12/edit')
    expect(takeLoginReturn()).toBeNull()
  })
})
