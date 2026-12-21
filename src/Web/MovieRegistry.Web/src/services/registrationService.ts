import { ApiError } from './httpClient'
import { userManagerClient } from './userManagerClient'

export interface Registration {
  status: 'NotRegistered' | 'Invited' | 'PendingApproval' | 'PendingActivation' | 'Active' |
    'Suspended' | 'Deleted' | 'Revoked' | 'Expired'
  invitationId: string | null
  mailboxVerified: boolean
}

export type RequiredDocumentAction =
  | { kind: 'Terms'; version: number; action: 'Agree' }
  | { kind: 'Privacy'; version: number; action: 'Acknowledge' }

interface InvitationPreview {
  kind: 'New' | 'Migration'
  requiredActions: RequiredDocumentAction[]
}

interface InvitationAcceptance {
  token: string
  userName?: string
  actions: (RequiredDocumentAction & { confirmed: true })[]
}

const requestSignal = (page: AbortSignal) => AbortSignal.any([page, AbortSignal.timeout(10_000)])

export const getRegistration = (signal: AbortSignal) =>
  userManagerClient.get<Registration>('users/me/registration', requestSignal(signal))

const writeOptions = (key: string, signal: AbortSignal) => ({
  headers: { 'Idempotency-Key': key },
  signal: requestSignal(signal),
})

export const previewInvitation = (token: string, signal: AbortSignal) =>
  userManagerClient.post<InvitationPreview>('invitations/preview', { token }, { signal: requestSignal(signal) })

export const getInvitationDocument = ({ kind, version }: RequiredDocumentAction, signal: AbortSignal) =>
  userManagerClient.get<{ body: string }>(`documents/${kind}/versions/${version}`, requestSignal(signal))

export const acceptInvitation = (input: InvitationAcceptance, key: string, signal: AbortSignal) =>
  userManagerClient.post<Registration>('invitations/accept', input, writeOptions(key, signal))

export const verifyInvitationMailbox = (invitationId: string, code: string, key: string, signal: AbortSignal) =>
  userManagerClient.post<Registration>(`invitations/${encodeURIComponent(invitationId)}/verify`,
    { code }, writeOptions(key, signal))

const problemMessages: Record<string, string> = {
  invitation_not_found: '招待を確認できませんでした。招待リンクと、サインインしたアカウントを確認してください。',
  invitation_unavailable: 'この招待は利用できません。有効期限切れ、取り消し、または別のアカウントで使用済みの可能性があります。招待した管理者に確認してください。',
  invitation_provider_mismatch: 'このアカウントでは申請できません。申請に使ったアカウントとサインイン方法を確認してください。',
  invitation_email_not_verified: '招待先と一致する確認済みメールアドレスが必要です。ログアウトし、招待リンクから対象のアカウントでログインし直してください。',
  invitation_already_pending: 'このアカウントには承認待ちの申請があります。利用状況を確認してください。',
  invitation_identity_bound: 'このアカウントは登録済みです。利用状況を確認してください。',
  invitation_email_in_use: '招待先のメールアドレスは登録済みです。招待した管理者に確認してください。',
  invitation_target_unavailable: 'この招待は利用できません。招待した管理者に確認してください。',
  invalid_invitation_input: '招待リンクを確認してください。',
  invalid_document_actions: '必要な文書を再確認し、同意・確認をすべて行ってください。',
  document_actions_changed: '必要な文書の版または操作が変わりました。招待内容を再確認してください。',
  invalid_mailbox_code: 'メールで受け取った確認コードを入力してください。',
  mailbox_code_incorrect: 'メール確認コードが一致しません。入力内容を確認してください。',
  mailbox_challenge_expired: 'メール確認コードの期限が切れました。管理者に新しいコードを依頼してください。',
  mailbox_challenge_locked: '入力回数の上限に達しました。管理者に新しいコードを依頼してください。',
  mailbox_challenge_unavailable: '利用できるメール確認コードがありません。管理者に確認してください。',
  invitation_already_accepted: 'この申請は承認済みです。利用状況を確認してください。',
}

export const registrationError = (error: unknown): string => {
  if (error instanceof ApiError) {
    if (error.code && Object.hasOwn(problemMessages, error.code)) return problemMessages[error.code]
    if (error.status === 429) return '操作回数の上限に達しました。時間をおいて再試行してください。'
    if (error.status === 401) return error.message
    if (error.status === 403) return 'このアカウントでは利用状況を確認できません。管理者にお問い合わせください。'
  }
  return '利用状況を確認できませんでした。時間をおいて再試行してください。'
}

export const canRetryRegistrationWrite = (error: unknown) =>
  !(error instanceof ApiError) || error.status >= 500 || error.status === 401 || error.status === 429
