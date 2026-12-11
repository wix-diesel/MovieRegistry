import { deploymentConfig } from '../deploymentConfig'

export const collectorApiBase = deploymentConfig?.collectorUrl ?? import.meta.env.VITE_API_BASE_URL ?? 'https://localhost:7224/api/v1'
export const registerApiBase = deploymentConfig?.registerUrl ?? import.meta.env.VITE_REGISTER_API_BASE_URL ?? 'https://localhost:7225/api/v1'
export const userManagerApiBase = deploymentConfig?.userManagerUrl ?? import.meta.env.VITE_USER_MANAGER_URL ?? 'https://localhost:7226/api/v1'

export const buildApiUrl = (base: string, path: string): string =>
  `${base.replace(/\/+$/, '')}/${path.replace(/^\/+/, '')}`

export const isTrustedApiUrl = (url: URL): boolean =>
  (url.protocol === 'https:' || url.protocol === 'http:') &&
  !url.username && !url.password && !/%2f|%5c/i.test(url.pathname) &&
  [collectorApiBase, registerApiBase, userManagerApiBase].some(base => {
    const endpoint = new URL(base, window.location.origin)
    const prefix = endpoint.pathname.replace(/\/+$/, '')
    return url.origin === endpoint.origin &&
      (url.pathname === prefix || url.pathname.startsWith(`${prefix}/`))
  })
