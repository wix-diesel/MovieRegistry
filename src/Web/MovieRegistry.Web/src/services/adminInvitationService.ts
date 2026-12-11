import type { AdminUserRole } from '../models/adminUser'
import { ApiError } from './httpClient'
import { userManagerClient } from './userManagerClient'

const path = '/admin/invitations'

export const invitationStatuses = {
  Issued: '発行済み',
  PendingApproval: '承認待ち',
  Accepted: '紐付け確定',
  Revoked: '取消済み',
  Expired: '期限切れ',
} as const

export type InvitationStatus = keyof typeof invitationStatuses

export interface AdminInvitation {
  invitationId: string
  email: string
  initialRole: AdminUserRole
  targetUserId: string | null
  status: InvitationStatus
  expiresAt: string
  eTag: string
  candidateUid?: string
  candidateProvider?: string
  candidateEmailMatches?: boolean
  verificationExpiresAt?: string
  mailboxVerifiedUntil?: string
}

interface InvitationPage {
  items: AdminInvitation[]
  totalItems: number
}

export interface InvitationIssue {
  email: string
  initialRole: AdminUserRole
}

export type KnownContact = 'InPerson' | 'KnownPhone' | 'KnownMessaging'

export type ApprovalProof = {
  verificationMethod: 'AdminIdentityConfirmed'
  verificationBasis: KnownContact
  code: string
  confirmEmailMismatch: boolean
} | {
  verificationMethod: 'MailboxChallengeConfirmed'
  verificationBasis: 'InvitationMailbox'
}

export interface IssuedInvitation {
  invitationId: string
  expiresAt: string
  url?: string
}

export interface MailboxChallenge {
  email: string
  expiresAt: string | null
  code?: string
}

interface InvitationApproval {
  status: string
}

const requestSignal = (signal: AbortSignal) => AbortSignal.any([signal, AbortSignal.timeout(15_000)])

export const listInvitations = (page: number, pageSize: number, status: InvitationStatus | '', signal: AbortSignal) => {
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (status) query.set('status', status)
  return userManagerClient.get<InvitationPage>(`${path}?${query}`, requestSignal(signal))
}

const writeOptions = (key: string, signal: AbortSignal, invitation?: AdminInvitation) => ({
  headers: { 'Idempotency-Key': key, ...(invitation && { 'If-Match': invitation.eTag }) },
  signal: requestSignal(signal),
})

const invitationPath = (invitation: AdminInvitation) => `${path}/${encodeURIComponent(invitation.invitationId)}`

export const issueInvitation = (input: InvitationIssue, key: string, signal: AbortSignal) =>
  userManagerClient.post<IssuedInvitation>(path, input, writeOptions(key, signal))

export const revokeInvitation = (invitation: AdminInvitation, key: string, signal: AbortSignal) =>
  userManagerClient.delete<void>(invitationPath(invitation), writeOptions(key, signal, invitation))

export const reissueInvitation = (invitation: AdminInvitation, key: string, signal: AbortSignal) =>
  userManagerClient.post<IssuedInvitation>(`${invitationPath(invitation)}/reissue`, undefined,
    writeOptions(key, signal, invitation))

export const issueMailboxChallenge = (invitation: AdminInvitation, key: string, signal: AbortSignal) =>
  userManagerClient.post<MailboxChallenge>(`${invitationPath(invitation)}/mailbox-challenge`, undefined,
    writeOptions(key, signal, invitation))

export const approveInvitation = (invitation: AdminInvitation, proof: ApprovalProof, key: string, signal: AbortSignal) =>
  userManagerClient.post<InvitationApproval>(`${invitationPath(invitation)}/approve`,
    { candidateUid: invitation.candidateUid, ...proof }, writeOptions(key, signal, invitation))

export const isUnconfirmedInvitationWrite = (error: unknown) =>
  !(error instanceof ApiError) || error.status >= 500 || error.status === 401 || error.status === 429 ||
  error.code === 'claims_stale'

const actionErrors: Record<string, string> = {
  invitation_challenge_incorrect: '本人確認番号が一致しません。本人から受け取った番号を確認してください。',
  invitation_challenge_expired: '確認期限が切れました。申請者に招待リンクから登録するよう案内してください。',
  invitation_already_reissued: 'この招待は再発行済みです。一覧で新しい招待を確認してください。',
  invitation_email_mismatch_confirmation_required: '招待先と異なるメールでの申請を確認してください。',
  invitation_mailbox_not_verified: '有効なメール確認がありません。一覧で申請の状態を確認してください。',
  invitation_candidate_mismatch: '申請者を確認できません。一覧から最新の申請を確認してください。',
  invitation_identity_bound: 'この申請者の UID は既に紐付けられています。',
  invalid_invitation_input: '招待先メールアドレスと初期ロールを確認してください。',
}

export const invitationError = (error: unknown): string => {
  if (error instanceof ApiError) {
    if (error.code && Object.hasOwn(actionErrors, error.code)) return actionErrors[error.code]
    switch (error.status) {
      case 400: return '入力内容を確認してください。'
      case 401: return error.message
      case 403: return 'この操作には最新の管理者権限が必要です。'
      case 404: return '対象の招待または招待管理 API を利用できません。'
      case 409:
      case 412: return '招待の状態が変わりました。一覧から最新の状態を確認してください。'
      case 410: return '招待が取り消されたか期限が切れました。一覧から最新の状態を確認してください。'
    }
  }
  return '招待管理サービスの応答を確認できませんでした。時間をおいて再試行してください。'
}
