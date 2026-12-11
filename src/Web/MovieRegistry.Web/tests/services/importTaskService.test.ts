import { beforeEach, describe, expect, it, vi } from 'vitest'
import { httpClient } from '../../src/services/httpClient'
import { createTaskFromCsv, createTaskFromIds, createTaskFromJson } from '../../src/services/importTaskService'

vi.mock('../../src/services/httpClient', () => ({
  httpClient: { post: vi.fn(), postForm: vi.fn() },
}))

beforeEach(() => {
  vi.clearAllMocks()
})

describe('一括登録リクエストの作品種別', () => {
  it.each(['Movie', 'Tv'] as const)('IDとCSVで種別 %s をAPIへ送る', async contentType => {
    await createTaskFromIds('1399,1396', 'Update', contentType)
    const [textUrl, body] = vi.mocked(httpClient.post).mock.calls[0]
    expect(new URL(textUrl).searchParams.get('contentType')).toBe(contentType)
    expect(new URL(textUrl).searchParams.get('duplicateMode')).toBe('Update')
    expect(body).toEqual({ text: '1399,1396' })

    const file = new File(['TMDB ID\n1399'], 'titles.csv', { type: 'text/csv' })
    await createTaskFromCsv(file, 'Skip', contentType)
    const [csvUrl, form] = vi.mocked(httpClient.postForm).mock.calls[0]
    expect(new URL(csvUrl).searchParams.get('contentType')).toBe(contentType)
    expect(form.get('file')).toBe(file)
  })

  it('未指定時は映画を選び、JSONには作品種別を付けない', async () => {
    await createTaskFromIds('550')
    expect(new URL(vi.mocked(httpClient.post).mock.calls[0][0]).searchParams.get('contentType')).toBe('Movie')
    await createTaskFromJson(new File(['[]'], 'titles.json'))
    expect(new URL(vi.mocked(httpClient.postForm).mock.calls[0][0]).searchParams.has('contentType')).toBe(false)
  })
})
