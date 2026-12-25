import { useState } from 'react'
import type { Asset, AssetReference, Page } from '../api'
import { useDebounced, useLoad } from '../hooks'
import { assetTypeName } from '../labels'
import { ErrorMessage } from './ErrorMessage'

/** Shows everything that was found except the asset with the id in "without". */
type Props = { chosen: AssetReference[]; without?: string; busy: boolean; onAdd: (asset: Asset) => void }

export function AssetPicker({ chosen, without, busy, onAdd }: Props) {
  const [text, setText] = useState('')
  const search = useDebounced(text.trim())
  const { data, error, reload } = useLoad<Page<Asset>>(
    search && `/api/assets?${new URLSearchParams({ pageSize: '10', search })}`)

  return (
    <div className="picker">
      <label>
        Varlık ara
        <input type="search" value={text} onChange={(event) => setText(event.target.value)} maxLength={200}
          placeholder="Adının bir bölümünü yaz" />
      </label>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {data?.totalCount === 0 && <p>Katalogda böyle bir varlık yok.</p>}
      {data && data.totalCount > 0 && (
        <ul className="assets">
          {data.items.filter((asset) => asset.id !== without).map((asset) => (
            <li key={asset.id}>
              <span><strong>{asset.name}</strong> {assetTypeName(asset.type)}, {asset.ownerTeam}</span>
              {chosen.some((other) => other.id === asset.id)
                ? <span className="muted">Eklendi</span>
                : <button type="button" disabled={busy} aria-label={`Ekle: ${asset.name}`} onClick={() => onAdd(asset)}>Ekle</button>}
            </li>
          ))}
        </ul>
      )}
      {data && data.totalCount > data.items.length && (
        <p className="muted">{data.totalCount} sonuçtan ilk {data.items.length} tanesi. Aramayı daralt.</p>
      )}
    </div>
  )
}
