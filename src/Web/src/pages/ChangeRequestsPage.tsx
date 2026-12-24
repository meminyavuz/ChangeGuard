import { Link, useSearchParams } from 'react-router'
import type { ChangeRequest, Page } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { useLoad } from '../hooks'
import { formatDate, requestStatusNames } from '../labels'

const PageSize = 20

export function ChangeRequestsPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1)
  const { data, error, reload } = useLoad<Page<ChangeRequest>>(`/api/change-requests?page=${page}&pageSize=${PageSize}`)

  return (
    <>
      <div className="title">
        <h1>Değişiklik talepleri</h1>
        <Link to="/change-requests/new" className="button primary">Yeni talep</Link>
      </div>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data && <List list={data} onPage={(next) => setSearchParams({ page: String(next) })} />}
    </>
  )
}

function List({ list, onPage }: { list: Page<ChangeRequest>; onPage: (page: number) => void }) {
  if (list.totalCount === 0) return <p>Henüz değişiklik talebi yok.</p>

  const lastPage = Math.ceil(list.totalCount / list.pageSize)
  return (
    <>
      <div className="table">
        <table>
          <thead>
            <tr><th>Başlık</th><th>Durum</th><th>Sahibi</th><th>Varlıklar</th><th>Oluşturulma</th></tr>
          </thead>
          <tbody>
            {list.items.map((item) => (
              <tr key={item.id}>
                <td><Link to={`/change-requests/${item.id}`}>{item.title}</Link></td>
                <td><span className={`badge ${item.status.toLowerCase()}`}>{requestStatusNames[item.status]}</span></td>
                <td>{item.ownerEmail}</td>
                <td>{item.assets.map((asset) => asset.name).join(', ') || '—'}</td>
                <td><time dateTime={item.createdAt}>{formatDate(item.createdAt)}</time></td>
              </tr>
            ))}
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
