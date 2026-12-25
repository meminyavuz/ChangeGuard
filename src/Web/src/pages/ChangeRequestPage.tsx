import { useState } from 'react'
import { Link, useLocation, useParams } from 'react-router'
import type { Approval, ChangeRequest, Impact } from '../api'
import { ApprovalPanel } from '../components/ApprovalPanel'
import { AssetPicker } from '../components/AssetPicker'
import { ChangeRequestForm } from '../components/ChangeRequestForm'
import { ErrorMessage } from '../components/ErrorMessage'
import { ImpactPanel } from '../components/ImpactPanel'
import { RequestTrack } from '../components/RequestTrack'
import { useAction, useLoad } from '../hooks'
import { assetTypeName, formatDate, requestState } from '../labels'
import { useSession } from '../session'

/** Calls onChange after every change, because it can also change what waits for the user. */
export function ChangeRequestPage({ onChange }: { onChange: () => void }) {
  const { id } = useParams()
  const url = `/api/change-requests/${encodeURIComponent(id!)}`
  const { data, error, reload } = useLoad<ChangeRequest>(url)

  return (
    <>
      <p><Link to="/change-requests">← Talepler</Link></p>
      {error && <ErrorMessage message={error.message} onRetry={error.status === 404 ? undefined : reload} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data && <Details key={data.id} changeRequest={data} url={url} reload={() => { reload(); onChange() }} />}
    </>
  )
}

// The rules here only decide which buttons are visible. The services check every action themselves.
function Details({ changeRequest, url, reload }: { changeRequest: ChangeRequest; url: string; reload: () => void }) {
  const { request, user } = useSession()
  const { state } = useLocation()
  const [editing, setEditing] = useState(false)
  const [cancelling, setCancelling] = useState(false)

  const { assets, status } = changeRequest
  const isOwner = changeRequest.ownerId === user!.id
  const isApprover = user!.roles.includes('Approver')
  const isDraft = status === 'Draft'

  const wasSubmitted = status === 'Submitted' || changeRequest.submittedAt !== null
  const approval = useLoad<Approval>(wasSubmitted ? `${url}/approval` : null)
  const notStarted = approval.error?.status === 404

  // Once there is an approval, its own impact counts: the one that the approvers decide about.
  const needsImpact = assets.length > 0 && (isDraft || (status === 'Submitted' && notStarted))
  const impact = useLoad<Impact>(needsImpact ? `${url}/impact` : null, assets.map((asset) => asset.id).join())

  const { busy, error, run } = useAction(() => {
    reload()
    approval.reload()
  })
  const post = (path: string, body?: unknown) => run(() => request(`${url}/${path}`, { method: 'POST', body }))

  return (
    <>
      <div className="heading">
        <h1>{changeRequest.title}</h1>
      </div>
      <p className="muted">{changeRequest.ownerEmail}, {formatDate(changeRequest.createdAt)}</p>
      <RequestTrack request={changeRequest} state={requestState(changeRequest, approval.data ?? (notStarted ? null : undefined))} />
      {error && <ErrorMessage message={error} />}
      {state?.assetNotAdded && assets.length === 0 && <ErrorMessage message={`Varlık eklenemedi. ${state.assetNotAdded}`} />}

      {editing && isDraft
        ? (
          <ChangeRequestForm initial={changeRequest} saveLabel="Kaydet" busy={busy} onCancel={() => setEditing(false)}
            onSave={(input) => run(async () => {
              await request(url, { method: 'PUT', body: input })
              setEditing(false)
            })} />
        )
        : <p className="reason">{changeRequest.reason}</p>}

      <section className="panel">
        <h2>Değişecek varlıklar</h2>
        {assets.length === 0 && <p>Henüz varlık eklenmedi.</p>}
        <ul className="assets">
          {assets.map((asset) => (
            <li key={asset.id}>
              <span><Link to={`/catalog/${asset.id}`}>{asset.name}</Link> {assetTypeName(asset.type)}</span>
              {isOwner && isDraft && (
                <button type="button" disabled={busy} aria-label={`Çıkar: ${asset.name}`}
                  onClick={() => run(() => request(`${url}/assets/${asset.id}`, { method: 'DELETE' }))}>Çıkar</button>
              )}
            </li>
          ))}
        </ul>
        {isOwner && isDraft && (
          <AssetPicker chosen={assets} busy={busy}
            onAdd={(asset) => run(() => request(`${url}/assets/${asset.id}`, { method: 'PUT' }))} />
        )}
      </section>

      {needsImpact && !impact.data && !impact.error && <p role="status">Etki hesaplanıyor…</p>}
      {impact.error && <ErrorMessage message={`Etki hesaplanamadı. ${impact.error.message}`} onRetry={impact.reload} />}
      {impact.data && <ImpactPanel impact={impact.data} changed={assets} title="Etki" />}
      {approval.data && <ImpactPanel impact={approval.data} changed={assets} title="Onay başladığındaki etki" />}

      {approval.error && !notStarted && <ErrorMessage message={approval.error.message} onRetry={approval.reload} />}
      {(approval.data || (notStarted && status === 'Submitted')) && (
        <ApprovalPanel approval={approval.data ?? null} cancelled={status === 'Cancelled'} busy={busy}
          canStart={isOwner || isApprover}
          canDecide={isApprover && !isOwner && status === 'Submitted' && approval.data?.status === 'Pending'
            && !approval.data.decisions.some((decision) => decision.approverId === user!.id)}
          onStart={() => post('approval')}
          onApprove={(comment) => post('approval/approve', { comment })}
          onReject={(reason) => post('approval/reject', { reason })} />
      )}

      {isOwner && status !== 'Cancelled' && (
        <div className="actions">
          {isDraft && (
            <button type="button" className="primary" disabled={busy || editing || assets.length === 0}
              onClick={() => post('submit')}>Onaya gönder</button>
          )}
          {isDraft && !editing && <button type="button" onClick={() => setEditing(true)}>Düzenle</button>}
          {cancelling
            ? (
              <>
                <button type="button" className="danger" disabled={busy} onClick={() => post('cancel')}>Evet, iptal et</button>
                <button type="button" onClick={() => setCancelling(false)}>Vazgeç</button>
              </>
            )
            : <button type="button" onClick={() => setCancelling(true)}>Talebi iptal et</button>}
        </div>
      )}
    </>
  )
}
