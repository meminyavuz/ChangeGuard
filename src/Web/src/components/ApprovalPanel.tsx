import { useState } from 'react'
import type { Approval } from '../api'
import { approvalStatusNames, formatDate } from '../labels'
import { ErrorMessage } from './ErrorMessage'

type Props = {
  /** Null when the approval was not started. */
  approval: Approval | null
  cancelled: boolean
  canStart: boolean
  canDecide: boolean
  busy: boolean
  onStart: () => void
  onApprove: (comment: string | null) => void
  onReject: (reason: string) => void
}

export function ApprovalPanel({ approval, cancelled, canStart, canDecide, busy, onStart, onApprove, onReject }: Props) {
  if (!approval) {
    return (
      <section className="panel">
        <h2>Onay</h2>
        <p>Onay henüz başlatılmadı.</p>
        {canStart && <button type="button" className="primary" disabled={busy} onClick={onStart}>Onayı başlat</button>}
      </section>
    )
  }

  return (
    <section className="panel">
      <h2>
        Onay{' '}
        {!cancelled && (
          <span className={`badge ${approval.status.toLowerCase()}`}>{approvalStatusNames[approval.status]}</span>
        )}
      </h2>
      {cancelled && <p className="error">Talep iptal edildiği için bu onay geçersizdir.</p>}
      <p>{approval.approvalCount} / {approval.requiredApprovals} onay</p>
      <p className="muted">{approval.startedByEmail} başlattı, {formatDate(approval.startedAt)}</p>
      {approval.decisions.length > 0 && (
        <ul className="decisions">
          {approval.decisions.map((decision) => (
            <li key={decision.approverId}>
              <span>
                <strong>{decision.approverEmail}</strong> {decision.outcome === 'Approved' ? 'onayladı' : 'reddetti'},{' '}
                {formatDate(decision.decidedAt)}
              </span>
              {decision.comment && <p>{decision.comment}</p>}
            </li>
          ))}
        </ul>
      )}
      {canDecide && <Decision busy={busy} onApprove={onApprove} onReject={onReject} />}
    </section>
  )
}

function Decision({ busy, onApprove, onReject }: Pick<Props, 'busy' | 'onApprove' | 'onReject'>) {
  const [comment, setComment] = useState('')
  const [reasonMissing, setReasonMissing] = useState(false)

  function reject() {
    setReasonMissing(!comment.trim())
    if (comment.trim()) onReject(comment.trim())
  }

  return (
    <div className="decision">
      <label>
        Açıklama
        <textarea value={comment} onChange={(event) => setComment(event.target.value)} maxLength={1000} rows={3} />
      </label>
      {reasonMissing && <ErrorMessage message="Reddetmek için gerekçe yazmalısın." />}
      <div className="actions">
        <button type="button" className="primary" disabled={busy} onClick={() => onApprove(comment.trim() || null)}>Onayla</button>
        <button type="button" className="danger" disabled={busy} onClick={reject}>Reddet</button>
      </div>
    </div>
  )
}
