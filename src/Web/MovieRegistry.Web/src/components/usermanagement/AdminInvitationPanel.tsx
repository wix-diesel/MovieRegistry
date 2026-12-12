import { formatLocalDateTime } from '../../utils/apiDateTime'
import { useEffect, useState } from 'react'
import { invitationError, invitationStatuses, listInvitations } from '../../services/adminInvitationService'
import type { AdminInvitation, InvitationStatus } from '../../services/adminInvitationService'
import { AdminInvitationDialog } from './AdminInvitationDialog'
import type { InvitationAction } from './AdminInvitationDialog'
import { emailMatchLabel, isCurrent, providerLabel } from './invitationDisplay'

const PAGE_SIZE = 20

type Listing =
  | { items: AdminInvitation[]; total: number }
  | { error: string }
  | null

export const AdminInvitationPanel = ({ onApproved }: { onApproved: () => void }) => {
  const [listing, setListing] = useState<Listing>(null)
  const [page, setPage] = useState(1)
  const [filter, setFilter] = useState<InvitationStatus | ''>('')
  const [revision, setRevision] = useState(0)
  const [action, setAction] = useState<InvitationAction | null>(null)
  const [notice, setNotice] = useState<string>()

  const refresh = () => {
    setListing(null)
    setRevision(previous => previous + 1)
  }

  useEffect(() => {
    const controller = new AbortController()
    void listInvitations(page, PAGE_SIZE, filter, controller.signal).then(result => {
      if (controller.signal.aborted) return
      const lastPage = Math.max(1, Math.ceil(result.totalItems / PAGE_SIZE))
      if (page > lastPage) {
        setPage(lastPage)
        return
      }
      setListing({ items: result.items, total: result.totalItems })
    }).catch(error => {
      if (!controller.signal.aborted) setListing({ error: invitationError(error) })
    })
    return () => controller.abort()
  }, [filter, page, revision])

  const open = (target: InvitationAction) => {
    setNotice(undefined)
    setAction(target)
  }

  const changePage = (target: number) => {
    setListing(null)
    setPage(target)
  }

  const ready = listing && 'items' in listing ? listing : null

  return (
    <section className="theater-panel settings-stack" aria-labelledby="invitation-heading">
      <div className="settings-panel-heading">
        <h2 id="invitation-heading" tabIndex={-1}>招待管理</h2>
        <button type="button" className="theater-button theater-button-primary" disabled={!ready} onClick={() => open({ kind: 'issue' })}>
          <span className="material-symbols-outlined" aria-hidden="true">add</span>
          招待を発行
        </button>
      </div>
      <div className="settings-actions invitation-toolbar">
        <div className="user-dialog-field">
          <label htmlFor="invitation-filter">招待の状態</label>
          <select id="invitation-filter" value={filter} onChange={event => {
            changePage(1)
            setFilter(event.target.value as InvitationStatus | '')
          }}>
            <option value="">すべて</option>
            {Object.entries(invitationStatuses).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </div>
        <button type="button" className="theater-button" onClick={refresh}>
          招待一覧を更新
        </button>
      </div>
      {notice && <p role="status">{notice}</p>}
      <div className="settings-stack">
        {!listing && <p className="settings-notice" role="status">招待一覧を読み込み中…</p>}
        {listing && 'error' in listing && <p className="settings-notice settings-error" role="alert">{listing.error}</p>}
        {ready?.items.length === 0 && <p className="settings-notice">該当する招待はありません。</p>}
        {ready && ready.items.length > 0 && (
          <div className="settings-table-scroll invitation-table-scroll" tabIndex={0} role="region" aria-label="招待一覧の表">
            <table className="settings-table" aria-label="招待一覧">
              <thead>
                <tr><th scope="col">招待</th><th scope="col">初期ロール</th><th scope="col">状態・有効期限</th>
                  <th scope="col">申請・本人確認</th><th scope="col">操作</th></tr>
              </thead>
              <tbody>
                {ready.items.map(item => {
                  const { status } = item
                  const expired = !isCurrent(item.expiresAt)
                  const pending = status === 'PendingApproval'
                  const displayStatus = expired && (pending || status === 'Issued') ? 'Expired' : status
                  return (
                    <tr key={item.invitationId}>
                      <td>{item.email}<br /><small className="settings-help" title="招待 ID">{item.invitationId}</small></td>
                      <td>{item.initialRole}</td>
                      <td>
                        <span className={`settings-chip user-status user-status--${displayStatus.toLowerCase()}`}>
                          {invitationStatuses[displayStatus]}
                        </span>
                        <br /><time dateTime={item.expiresAt}>{formatLocalDateTime(item.expiresAt)}</time>
                      </td>
                      <td>{pending ? (
                        <dl className="invitation-verification">
                          <dt>UID</dt><dd>{item.candidateUid ?? '不明'}</dd>
                          <dt>プロバイダー</dt><dd>{providerLabel(item.candidateProvider)}</dd>
                          <dt>プロバイダーのメール</dt><dd>{emailMatchLabel(item.candidateEmailMatches)}</dd>
                          <dt>本人確認番号</dt><dd>{isCurrent(item.verificationExpiresAt) && item.verificationExpiresAt
                            ? `未照合（${formatLocalDateTime(item.verificationExpiresAt)}まで）` : '有効な確認番号なし'}</dd>
                          <dt>メール所有確認</dt><dd>{isCurrent(item.mailboxVerifiedUntil) ? '確認済み' : '有効な確認なし'}</dd>
                        </dl>
                      ) : '—'}</td>
                      <td>
                        <div className="row-actions">
                          {pending && !expired && item.candidateUid && (
                            <>
                              <button type="button" className="theater-button theater-button-primary"
                                onClick={() => open({ kind: 'approve', invitation: item })}>本人確認と承認</button>
                              {item.candidateEmailMatches === true && !isCurrent(item.mailboxVerifiedUntil) && (
                                <button type="button" className="theater-button"
                                  onClick={() => open({ kind: 'mailbox', invitation: item })}>メール確認コードを発行</button>
                              )}
                            </>
                          )}
                          {status !== 'Accepted' && (
                            <button type="button" className="theater-button"
                              onClick={() => open({ kind: 'reissue', invitation: item })}>再発行</button>
                          )}
                          {status !== 'Accepted' && status !== 'Revoked' && (
                            <button type="button" className="theater-button"
                              onClick={() => open({ kind: 'revoke', invitation: item })}>取消</button>
                          )}
                        </div>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
        {ready && ready.total > PAGE_SIZE && (
          <div className="settings-pagination">
            <span className="settings-help">{page} / {Math.ceil(ready.total / PAGE_SIZE)} ページ（{ready.total} 件）</span>
            <div className="settings-actions">
              <button type="button" className="theater-icon-button" disabled={page === 1} onClick={() => changePage(page - 1)}
                aria-label="招待一覧の前のページ">‹</button>
              <button type="button" className="theater-icon-button" disabled={page * PAGE_SIZE >= ready.total}
                onClick={() => changePage(page + 1)} aria-label="招待一覧の次のページ">›</button>
            </div>
          </div>
        )}
      </div>
      {action && <AdminInvitationDialog action={action} onClose={() => setAction(null)} onChange={(message, approved) => {
        setNotice(message)
        refresh()
        if (approved) onApproved()
      }} />}
    </section>
  )
}
