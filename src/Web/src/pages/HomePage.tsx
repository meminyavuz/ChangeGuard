import { Link } from 'react-router'
import type { ChangeRequest, Page } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { Icon } from '../components/Icon'
import { ImpactExplorer } from '../components/ImpactExplorer'
import { RequestTrack } from '../components/RequestTrack'
import { useApprovals, useLoad, type Decisions } from '../hooks'
import { formatAge, requestState, riskNames } from '../labels'

type Task = { key: string; to: string; title: string; detail: string; action: string; tone: string }

export function HomePage({ decisions }: { decisions: Decisions }) {
  const drafts = useLoad<Page<ChangeRequest>>('/api/change-requests?mine=true&status=Draft&pageSize=5')
  const submitted = useLoad<Page<ChangeRequest>>('/api/change-requests?mine=true&status=Submitted&pageSize=20')
  const recent = useLoad<Page<ChangeRequest>>('/api/change-requests?pageSize=6')
  const approvals = useApprovals([...(submitted.data?.items ?? []), ...(recent.data?.items ?? [])])

  const loads = [decisions, drafts, submitted, recent, approvals]
  const error = loads.find((load) => load.error)?.error
  const tasks: Task[] = [
    ...(decisions.items ?? []).map((item): Task => ({
      key: `decide ${item.changeRequestId}`, to: `/change-requests/${item.changeRequestId}`, title: item.title,
      detail: `${riskNames[item.risk]}, ${item.requesterEmail} ${formatAge(item.startedAt)} onaya sundu`,
      action: 'Karar ver', tone: `risk-${item.risk.toLowerCase()}`,
    })),
    ...(approvals.byRequest ? submitted.data?.items ?? [] : [])
      .filter((item) => !approvals.byRequest!.has(item.id))
      .map((item): Task => ({
        key: `start ${item.id}`, to: `/change-requests/${item.id}`, title: item.title,
        detail: 'Gönderdin ama onayı henüz başlatmadın', action: 'Onayı başlat', tone: '',
      })),
    ...(drafts.data?.items ?? []).map((item): Task => ({
      key: `draft ${item.id}`, to: `/change-requests/${item.id}`, title: item.title,
      detail: item.assets.length === 0 ? 'Taslağında henüz varlık yok' : 'Taslağın gönderilmeyi bekliyor',
      action: 'Devam et', tone: '',
    })),
  ]
  const loaded = decisions.items && drafts.data && submitted.data && approvals.byRequest

  return (
    <>
      <ImpactExplorer />
      {error && <ErrorMessage message={error.message} onRetry={() => loads.forEach((load) => load.reload())} />}
      <div className="columns">
        <section aria-labelledby="tasks">
          <h2 id="tasks">Senden beklenenler</h2>
          {!loaded && !error && <p role="status">Yükleniyor…</p>}
          {loaded && tasks.length === 0 && <p className="calm">Şu an senden beklenen bir iş yok.</p>}
          <ul className="tasks">
            {tasks.map((task) => (
              <li key={task.key} className={task.tone}>
                <Link to={task.to}>
                  <span><strong>{task.title}</strong> <span className="muted">{task.detail}</span></span>
                  <span className="go">{task.action} <Icon name="arrow" /></span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
        <section aria-labelledby="recent">
          <h2 id="recent">Son talepler</h2>
          {recent.data?.totalCount === 0 && (
            <p className="calm">Henüz değişiklik talebi yok. Yukarıdan bir varlık seçerek ilkini açabilirsin.</p>
          )}
          <ul className="recent">
            {recent.data?.items.map((item) => {
              const state = requestState(item, approvals.byRequest && (approvals.byRequest.get(item.id) ?? null))
              return (
                <li key={item.id}>
                  <Link to={`/change-requests/${item.id}`}><strong>{item.title}</strong></Link>
                  <span className="muted">{item.ownerEmail}, {formatAge(item.createdAt)}</span>
                  <span className="state"><RequestTrack request={item} state={state} small /> {state.label}</span>
                </li>
              )
            })}
          </ul>
          {recent.data && recent.data.totalCount > 0 && <p><Link to="/change-requests">Bütün talepler</Link></p>}
        </section>
      </div>
    </>
  )
}
