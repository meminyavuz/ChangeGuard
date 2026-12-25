import { Link, useSearchParams } from 'react-router'
import type { AuditEntry, Page } from '../api'
import { auditTypes, describeEntry } from '../audit'
import { ErrorMessage } from '../components/ErrorMessage'
import { Pager } from '../components/Pager'
import { useLoad } from '../hooks'
import { formatDay, formatTime } from '../labels'

/** The start of a day where the user is, or of a later one. Empty when the text is not a date. */
function startOf(day: string, daysLater = 0) {
  const [year, month, date] = day.split('-').map(Number)
  const start = new Date(year!, month! - 1, date! + daysLater)
  return Number.isNaN(start.getTime()) ? '' : start.toISOString()
}

export function AuditPage() {
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)
  const [type, actorId, from, to] = ['type', 'actorId', 'from', 'to'].map((name) => params.get(name) ?? '') as [string, string, string, string]
  const filters = { type, actorId, from, to }

  const query = new URLSearchParams({ page: String(page), pageSize: '50' })
  // The service does not include the end, but a person who chooses a last day means the whole day.
  for (const [name, value] of Object.entries({ type, actorId, from: from && startOf(from), to: to && startOf(to, 1) })) {
    if (value) query.set(name, value)
  }
  const { data, error, reload } = useLoad<Page<AuditEntry>>(`/api/audit-entries?${query}`)
  const days = Map.groupBy(data?.items ?? [], (entry) => formatDay(entry.occurredAt))
  const filtered = Object.values(filters).some(Boolean)

  const filter = (change: Record<string, string>) =>
    setParams(Object.fromEntries(Object.entries({ ...filters, ...change }).filter(([, value]) => value)))

  return (
    <>
      <h1>Denetim kayıtları</h1>
      <p className="muted">Kim, neyi, ne zaman yaptı? Bu kayıtlar değiştirilemez ve silinemez.</p>
      <div className="filters">
        <label className="inline">
          İşlem
          <select value={type} onChange={(event) => filter({ type: event.target.value })}>
            <option value="">Hepsi</option>
            {auditTypes.map(([key, name]) => <option key={key} value={key}>{name}</option>)}
          </select>
        </label>
        <label className="inline">
          İlk gün
          <input type="date" value={from} max={to || undefined} onChange={(event) => filter({ from: event.target.value })} />
        </label>
        <label className="inline">
          Son gün
          <input type="date" value={to} min={from || undefined} onChange={(event) => filter({ to: event.target.value })} />
        </label>
        {actorId && <span>Yalnızca <strong>{data?.items[0]?.actorName ?? 'seçilen kişi'}</strong></span>}
        {filtered && <button type="button" className="link" onClick={() => setParams({})}>Süzgeçleri temizle</button>}
      </div>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data?.items.length === 0 && <p className="calm">{filtered || page > 1 ? 'Bu filtreye uyan kayıt yok.' : 'Henüz kayıt yok.'}</p>}
      {[...days].map(([day, entries]) => (
        <section key={day}>
          <h2 className="day">{day}</h2>
          <ol className="audit">
            {entries.map((entry) => {
              const { text, more, to: target } = describeEntry(entry)
              return (
                <li key={entry.id}>
                  <time dateTime={entry.occurredAt}>{formatTime(entry.occurredAt)}</time>
                  <div>
                    {entry.actorId
                      ? <button type="button" className="link" title="Yalnızca onun yaptıklarını göster" onClick={() => filter({ actorId: entry.actorId! })}>{entry.actorName}</button>
                      : <strong>Sistem</strong>}
                    {target ? <Link to={target}>{text}</Link> : <span>{text}</span>}
                    {more && <span className="muted">{more}</span>}
                    <details>
                      <summary>Ham kayıt</summary>
                      <pre>{entry.type}{'\n'}{JSON.stringify(entry.details, null, 2)}</pre>
                    </details>
                  </div>
                </li>
              )
            })}
          </ol>
        </section>
      ))}
      {data && <Pager list={data} onPage={(next) => filter({ page: String(next) })} />}
    </>
  )
}
