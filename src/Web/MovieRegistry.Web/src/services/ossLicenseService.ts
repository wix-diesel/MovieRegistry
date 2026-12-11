export interface OssLicense {
  name: string
  version: string
  identifier?: string
  text?: string
}

const isLicense = (value: unknown): value is OssLicense => {
  if (!value || typeof value !== 'object') return false
  const item = value as Record<string, unknown>
  return typeof item.name === 'string' && item.name.length > 0
    && typeof item.version === 'string' && item.version.length > 0
    && (item.identifier === undefined || typeof item.identifier === 'string')
    && (item.text === undefined || typeof item.text === 'string')
}

export async function getOssLicenses(signal?: AbortSignal): Promise<OssLicense[]> {
  const response = await fetch(`${import.meta.env.BASE_URL}oss-licenses.json`, { signal, cache: 'no-cache' })
  if (!response.ok) throw new Error('ライセンス情報を読み込めませんでした。')
  const data: unknown = await response.json()
  if (!Array.isArray(data) || !data.every(isLicense)) {
    throw new Error('ライセンス情報の形式が正しくありません。')
  }
  return data
}
