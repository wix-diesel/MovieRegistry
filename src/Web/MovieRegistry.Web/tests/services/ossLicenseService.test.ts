import { afterEach, describe, expect, it, vi } from 'vitest'
import { getOssLicenses } from '../../src/services/ossLicenseService'

afterEach(() => vi.unstubAllGlobals())

describe('ライセンスJSONの読み込み', () => {
  it.each([{}, null, [{ name: 'x' }], [{ name: 'x', version: '1', text: 123 }], '<html>SPA fallback</html>'])(
    '不正な生成物を成功扱いしない: %j', async data => {
      vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => data }))
      await expect(getOssLicenses()).rejects.toThrow('形式が正しくありません')
    },
  )

  it('生成JSONのURLと中断シグナルをfetchに渡す', async () => {
    const fetch = vi.fn().mockResolvedValue({ ok: true, json: async () => [] })
    vi.stubGlobal('fetch', fetch)
    const controller = new AbortController()
    await getOssLicenses(controller.signal)
    expect(fetch).toHaveBeenCalledWith('/oss-licenses.json', { signal: controller.signal, cache: 'no-cache' })
  })
})
