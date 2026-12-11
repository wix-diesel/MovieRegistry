import type { OwnershipImportItem, OwnershipImportResult } from '../models/ownershipImport'
import { httpClient } from './httpClient'

const BASE_PATH = '/users/me/movies/ownership/bulk'

export const previewOwnershipImport = (items: OwnershipImportItem[]) =>
  httpClient.post<OwnershipImportResult[]>(`${BASE_PATH}/preview`, { items })

export const addOwnershipImport = (items: OwnershipImportItem[]) =>
  httpClient.post<OwnershipImportResult[]>(`${BASE_PATH}/add`, { items })
