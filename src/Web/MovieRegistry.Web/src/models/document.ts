export type DocumentKind = 'Terms' | 'Privacy'

export const documentKindLabels: Record<DocumentKind, string> = {
  Terms: '利用規約',
  Privacy: 'プライバシーポリシー',
}

export interface DocumentReference {
  kind: DocumentKind
  version: number
}

export type RequiredDocumentAction =
  | { kind: 'Terms'; version: number; action: 'Agree' }
  | { kind: 'Privacy'; version: number; action: 'Acknowledge' }

export type ConfirmedDocumentAction = RequiredDocumentAction & { confirmed: true }

/** 公開済みの指定版。日時は UTC。 */
export interface DocumentVersion extends DocumentReference {
  body: string
  changes: string
  publishedAt: string
  effectiveAt: string
  cancelledAt: string | null
  requiresAction: boolean
}

interface LastDocumentAction {
  version: number
  action: RequiredDocumentAction['action']
  actedAt: string
}

interface DocumentChange {
  version: number
  changes: string
}

interface UserDocument {
  kind: DocumentKind
  status: 'Required' | 'NotRequired'
  currentVersion: number
  lastAction: LastDocumentAction | null
  initialExemptionVersion: number | null
  changes: DocumentChange[]
}

/** 登録済み本人の文書対応状況。日時は UTC。 */
export interface UserDocumentStatus {
  serverTime: string
  nextEffectiveAt: string | null
  requiredActions: RequiredDocumentAction[]
  documents: UserDocument[]
}
