import type { DocumentAccessState } from '../../auth/documentAccess'

export function documentRecoveryTitle(state: DocumentAccessState) {
  if (state.kind === 'checking') return 'アプリを開く準備をしています'
  const required = state.kind === 'ready' ? state.status.requiredActions : []
  if (state.kind === 'inactive') {
    return ['Suspended', 'Deleted'].includes(state.registration)
      ? 'アカウントを利用できません' : '利用状況の確認が必要です'
  }
  if (required.length === 0) return '文書の対応状況を確認'
  return required.every(action => action.version === 1)
    ? '文書の初回確認が必要です' : '文書の再確認が必要です'
}
