import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import type { Asset, Impact, Page } from '../api'
import { useDebounced, useLoad } from '../hooks'
import { assetTypeName } from '../labels'
import { ErrorMessage } from './ErrorMessage'
import { Icon } from './Icon'
import { ImpactPanel } from './ImpactPanel'

/** Shows what a change would affect before anybody writes a change request. */
export function ImpactExplorer() {
  const [params, setParams] = useSearchParams()
  const id = params.get('asset')

  return (
    <section className="explorer">
      <h1>Neyi değiştireceksin?</h1>
      {id
        ? <Result key={id} id={id} onBack={() => setParams({})} />
        : <Search onChoose={(asset) => setParams({ asset: asset.id })} />}
    </section>
  )
}

function Search({ onChoose }: { onChoose: (asset: Asset) => void }) {
  const [text, setText] = useState('')
  const search = useDebounced(text.trim())
  // Without a text these are a few examples to start with.
  const { data, error, reload } = useLoad<Page<Asset>>(
    `/api/assets?${new URLSearchParams(search ? { pageSize: '8', search } : { pageSize: '4' })}`)

  return (
    <>
      <p>Bir tablo, servis veya rapor seç. Kimlerin etkileneceğini talep açmadan gör.</p>
      <div className="search-line">
        <Icon name="search" />
        <input type="search" aria-label="Değişecek varlığı ara" placeholder="Örneğin: stok" maxLength={200}
          value={text} onChange={(event) => setText(event.target.value)} />
      </div>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {data?.totalCount === 0 && (
        <p>{search ? 'Katalogda böyle bir varlık yok.' : 'Katalog henüz boş. Varlıkları Admin veya CI bağlantısı ekler.'}</p>
      )}
      {data && data.totalCount > 0 && (
        <ul className="found" aria-label={search ? 'Bulunan varlıklar' : 'Örnek varlıklar'}>
          {data.items.map((asset) => (
            <li key={asset.id}>
              <button type="button" onClick={() => onChoose(asset)}>
                <strong>{asset.name}</strong> <span className="muted">{assetTypeName(asset.type)}, {asset.ownerTeam}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {data && search && data.totalCount > data.items.length && (
        <p className="muted">{data.totalCount} sonuçtan ilk {data.items.length} tanesi. Aramayı daralt.</p>
      )}
    </>
  )
}

function Result({ id, onBack }: { id: string; onBack: () => void }) {
  const url = `/api/assets/${encodeURIComponent(id)}`
  const asset = useLoad<Asset>(url)
  const impact = useLoad<Impact>(`${url}/impact`)
  const error = asset.error ?? impact.error

  if (error) {
    return (
      <>
        <ErrorMessage message={error.status === 404 ? 'Bu varlık katalogda yok.' : `Etki hesaplanamadı. ${error.message}`}
          onRetry={error.status === 404 ? undefined : () => { asset.reload(); impact.reload() }} />
        <p><button type="button" onClick={onBack}>Başka varlık seç</button></p>
      </>
    )
  }
  if (!asset.data || !impact.data) return <p role="status">Etki hesaplanıyor…</p>

  return (
    <>
      <div className="title">
        <p><Link to={`/catalog/${asset.data.id}`}>{asset.data.name}</Link> <span className="muted">{assetTypeName(asset.data.type)}, {asset.data.ownerTeam}</span></p>
        <div className="actions">
          <button type="button" onClick={onBack}>Başka varlık seç</button>
          <Link to={`/change-requests/new?asset=${asset.data.id}`} className="button primary">Bununla talep aç</Link>
        </div>
      </div>
      <ImpactPanel impact={impact.data} changed={[asset.data]} title="Değişirse" />
    </>
  )
}
