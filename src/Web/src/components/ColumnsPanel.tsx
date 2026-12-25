import { useState } from 'react'
import { Link } from 'react-router'
import type { AssetColumns } from '../api'
import { useLoad } from '../hooks'
import { formatAge, formatShortDay } from '../labels'
import { ErrorMessage } from './ErrorMessage'

const Few = 12

/** The columns of a table or view, and who is known to use them. */
export function ColumnsPanel({ url }: { url: string }) {
  const { data, error, reload } = useLoad<AssetColumns>(`${url}/columns`)
  const [search, setSearch] = useState('')
  const [all, setAll] = useState(false)

  const found = data?.columns.filter((column) => column.name.toLowerCase().includes(search.trim().toLowerCase())) ?? []
  const shown = all || search ? found : found.slice(0, Few)
  return (
    <section className="panel" aria-label="Kolonlar">
      <div className="title">
        <h2>Kolonlar {data && data.columns.length > 0 && <span className="muted">{data.columns.length}</span>}</h2>
        {data && data.columns.length > Few && (
          <input className="narrow" type="search" aria-label="Kolon ara" placeholder="Kolon ara" value={search} onChange={(event) => setSearch(event.target.value)} />
        )}
      </div>
      {error && <ErrorMessage message={`Kolonlar alınamadı. ${error.message}`} onRetry={reload} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data?.columns.length === 0 && <p className="muted">Kolonları henüz bilinmiyor. Yönetici onları veritabanından alabilir.</p>}
      {data && data.columns.length > 0 && (
        <>
          {data.unknownUsers.length > 0 && (
            <p className="notice">
              Bunların kullandığı kolonların tamamı bilinmiyor, yani her kolonu kullanıyor olabilirler:{' '}
              {data.unknownUsers.map((user, index) => (
                <span key={user.id}>{index > 0 && ', '}<Link to={`/catalog/${user.id}`}>{user.name}</Link></span>
              ))}.
            </p>
          )}
          <ul className="columns-list">
            {shown.map((column) => (
              <li key={column.name}>
                <span className="column-name">{column.name} <small className="muted">{column.dataType}</small></span>
                <span className="users">
                  {column.usedBy.map((user) => (
                    <span key={user.id}>
                      <Link to={`/catalog/${user.id}`}>{user.name}</Link>
                      {user.lastSeenAt && <small className="muted" title="Sorgularda son görülme"> {formatAge(user.lastSeenAt)}</small>}
                    </span>
                  ))}
                  {column.usedBy.length === 0 && <small className="muted">{data.unknownUsers.length > 0 ? 'Belirsiz' : 'Bilinen kullanan yok'}</small>}
                </span>
              </li>
            ))}
          </ul>
          {found.length === 0 && <p className="muted">Bu adda kolon yok.</p>}
          {found.length > shown.length && <button type="button" onClick={() => setAll(true)}>{found.length - shown.length} kolon daha</button>}
          <p className="muted">
            {data.queriesUntil
              ? <>Servislerin sorguları {data.queriesSince && `${formatShortDay(data.queriesSince)} – `}{formatShortDay(data.queriesUntil)} kaydından alındı. O sürede çalışmayan işler görünmez, bu yüzden “bilinen kullanan yok” kesin silinebilir demek değildir.</>
              : <>Kullananlar yalnızca foreign key ve view'lardan biliniyor, servislerin sorguları henüz alınmadı. Bu yüzden “bilinen kullanan yok” silinebilir demek değildir.</>}
          </p>
        </>
      )}
    </section>
  )
}
