import { buildApiUrl, userManagerApiBase } from './apiUrls'
import { httpClient } from './httpClient'

/** UserManager.API のオリジン（/api/vN を除いたベース） */
export const userManagerOrigin = userManagerApiBase.replace(/\/api\/v\d+\/*$/, '')

const url = (path: string) => new URL(buildApiUrl(userManagerApiBase, path), window.location.origin).href

export const userManagerClient = {
  requestWithStatus: <T>(path: string, init: RequestInit) => httpClient.requestWithStatus<T>(url(path), init, true),
  get: <T>(path: string, signal?: AbortSignal) => httpClient.get<T>(url(path), true, signal),
  post: <T>(path: string, body: unknown, options?: Parameters<typeof httpClient.post>[3]) =>
    httpClient.post<T>(url(path), body, true, options),
  put: <T>(path: string, body: unknown) => httpClient.put<T>(url(path), body),
  postForm: <T>(path: string, body: FormData) => httpClient.postForm<T>(url(path), body),
  delete: <T>(path: string, options?: Parameters<typeof httpClient.delete>[2]) =>
    httpClient.delete<T>(url(path), true, options),
}
