import type { DocumentKind, DocumentVersion, UserDocumentStatus } from '../models/document'
import { userManagerClient } from './userManagerClient'

/** 未公開または存在しない版は ApiError の 404 になる。 */
export const getDocumentVersion = (kind: DocumentKind, version: number, signal?: AbortSignal) =>
  userManagerClient.get<DocumentVersion>(`documents/${kind}/versions/${version}`, signal)

/** 未登録のアカウントは ApiError の 404 になる。 */
export const getCurrentUserDocumentStatus = (signal?: AbortSignal) =>
  userManagerClient.get<UserDocumentStatus>('users/me/documents', signal)
