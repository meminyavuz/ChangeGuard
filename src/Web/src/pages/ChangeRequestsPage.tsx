import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { ChangeRequest, Page } from '../api'
import { useSession } from '../session'

const PageSize = 20

const statusNames = { Draft: 'Taslak', Submitted: 'Gönderildi', Cancelled: 'İptal edildi' }

const dateFormat = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })

type Result = { list?: Page<ChangeRequest>; error?: string }

export function ChangeRequestsPage() {
  const { request } = useSession()
  const [searchParams, setSearchParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1)
  const [attempt, setAttempt] = useState(0)
  const [result, setResult] = useState<Result>({})

  useEffect(() => {
    const controller = new AbortController()
    setResult({})
    request<Page<ChangeRequest>>(
      `/api/change-requests?page=${page}&pageSize=${PageSize}`, { signal: controller.signal })
      .then((list) => setResult({ list }))
      .catch((error: Error) => {
        // Another page was opened in the meantime.
        if (!controller.signal.aborted) setResult({ error: error.message })
      })
    return () => controller.abort()
  }, [request, page, attempt])

  return (
    <>
      <h1>Değişiklik talepleri</h1>
      {result.error && (
        <div role="alert" className="error">
          <p>{result.error}</p>
          <button type="button" onClick={() => setAttempt(attempt + 1)}>Tekrar dene</button>
        </div>
      )}
      {!result.error && !result.list && <p role="status">Yükleniyor…</p>}
      {result.list && <List list={result.list} onPage={(next) => setSearchParams({ page: String(next) })} />}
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
                <td>{item.title}</td>
                <td><span className={`badge ${item.status.toLowerCase()}`}>{statusNames[item.status]}</span></td>
                <td>{item.ownerEmail}</td>
                <td>{item.assets.map((asset) => asset.name).join(', ') || '—'}</td>
                <td><time dateTime={item.createdAt}>{dateFormat.format(new Date(item.createdAt))}</time></td>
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
