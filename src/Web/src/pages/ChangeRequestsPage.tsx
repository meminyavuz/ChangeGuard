import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import type { ApprovalSummary, ChangeRequest, Page } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { Icon } from '../components/Icon'
import { useApprovals, useDebounced, useLoad } from '../hooks'
import { formatDate, requestState, requestStatusNames, riskNames } from '../labels'

const PageSize = 20
const statuses = Object.entries(requestStatusNames)

export function ChangeRequestsPage() {
  // The filters are in the address, so that a filtered list can be bookmarked and "back" works.
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)
  const status = statuses.some(([key]) => key === params.get('status')) ? params.get('status')! : ''
  const mine = params.get('mine') === 'true'
  const search = params.get('search') ?? ''

  const filters = { ...(search && { search }), ...(status && { status }), ...(mine && { mine: 'true' }) }
  const query = new URLSearchParams({ page: String(page), pageSize: String(PageSize), ...filters })
  const { data, error, reload } = useLoad<Page<ChangeRequest>>(`/api/change-requests?${query}`)
  const approvals = useApprovals(data?.items ?? [])

  function filter(change: Record<string, string>, replace = false) {
    const next = Object.entries({ ...filters, ...change }).filter(([, value]) => value)
    setParams(Object.fromEntries(next), { replace })
  }

  return (
    <>
      <div className="title">
        <h1>Değişiklik talepleri</h1>
        <Link to="/change-requests/new" className="button primary"><Icon name="plus" /> Yeni talep</Link>
      </div>
      <div className="filters">
        <SearchField value={search} onSearch={(text) => filter({ search: text }, true)} />
        <div className="choice" role="group" aria-label="Durum">
          {[['', 'Hepsi'], ...statuses].map(([key, name]) => (
            <button key={key} type="button" aria-pressed={status === key} onClick={() => filter({ status: key! })}>{name}</button>
          ))}
        </div>
        <label className="check">
          <input type="checkbox" checked={mine} onChange={(event) => filter({ mine: event.target.checked ? 'true' : '' })} />
          Yalnızca benimkiler
        </label>
      </div>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {approvals.error && <ErrorMessage message={`Onay durumları alınamadı. ${approvals.error.message}`} onRetry={approvals.reload} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data && (
        <List list={data} approvals={approvals.byRequest} filtered={Object.keys(filters).length > 0}
          onPage={(next) => filter({ page: String(next) })} />
      )}
    </>
  )
}

function SearchField({ value, onSearch }: { value: string; onSearch: (text: string) => void }) {
  const [text, setText] = useState(value)
  const settled = useDebounced(text.trim())

  useEffect(() => {
    if (settled !== value) onSearch(settled)
    // Only when the user typed something, not when the address changes.
  }, [settled])

  // The address changed without this field, for example through the menu.
  useEffect(() => {
    if (value !== settled) setText(value)
  }, [value])

  return (
    <div className="search-line">
      <Icon name="search" />
      <input type="search" aria-label="Başlıkta ara" placeholder="Başlıkta ara" maxLength={200} value={text}
        onChange={(event) => setText(event.target.value)} />
    </div>
  )
}

type ListProps = {
  list: Page<ChangeRequest>
  approvals?: Map<string, ApprovalSummary>
  filtered: boolean
  onPage: (page: number) => void
}

function List({ list, approvals, filtered, onPage }: ListProps) {
  if (list.totalCount === 0) {
    return <p className="calm">{filtered ? 'Bu filtreye uyan talep yok.' : 'Henüz değişiklik talebi yok.'}</p>
  }

  const lastPage = Math.ceil(list.totalCount / list.pageSize)
  return (
    <>
      <div className="table">
        <table>
          <thead>
            <tr><th>Başlık</th><th>Durum</th><th>Risk</th><th>Sahibi</th><th>Varlıklar</th><th>Oluşturulma</th></tr>
          </thead>
          <tbody>
            {list.items.map((item) => {
              const approval = approvals?.get(item.id)
              const state = requestState(item, approvals && (approval ?? null))
              return (
                <tr key={item.id}>
                  <td><Link to={`/change-requests/${item.id}`}>{item.title}</Link></td>
                  <td><span className={`badge ${state.key}`}>{state.label}</span></td>
                  <td>{approval ? <span className={`badge risk-${approval.risk.toLowerCase()}`}>{riskNames[approval.risk]}</span> : '—'}</td>
                  <td>{item.ownerEmail}</td>
                  <td>{item.assets.map((asset) => asset.name).join(', ') || '—'}</td>
                  <td><time dateTime={item.createdAt}>{formatDate(item.createdAt)}</time></td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {lastPage > 1 && (
        <div className="pages">
          <button type="button" disabled={list.page <= 1} onClick={() => onPage(list.page - 1)}>Önceki</button>
          <span>Sayfa {list.page} / {lastPage}</span>
          <button type="button" disabled={list.page >= lastPage} onClick={() => onPage(list.page + 1)}>Sonraki</button>
        </div>
      )}
    </>
  )
}
