import { useState } from 'react'
import { Link } from 'react-router'
import type { ChangedAsset, ColumnChange } from '../api'
import { assetTypeName, describeChange } from '../labels'
import { ColumnChangesForm } from './ColumnChangesForm'

type Props = {
  assets: ChangedAsset[]
  canChange: boolean
  busy: boolean
  onRemove: (id: string) => void
  onSaveColumns: (id: string, changes: ColumnChange[]) => void
}

/** What a request changes: whole assets, or only some columns of a table. */
export function ChangedAssets({ assets, canChange, busy, onRemove, onSaveColumns }: Props) {
  const [editing, setEditing] = useState<string | null>(null)

  return (
    <ul className="assets changes">
      {assets.map((asset) => {
        const changes = asset.columnChanges ?? []
        const hasColumns = asset.type === 'Table' || asset.type === 'View'
        return (
          <li key={asset.id} aria-label={asset.name}>
            <div className="row">
              <div className="grow">
                <span><Link to={`/catalog/${asset.id}`}>{asset.name}</Link> <span className="muted">{assetTypeName(asset.type)}</span></span>
                {changes.length > 0
                  ? (
                    <ul className="tags" aria-label="Değişecek kolonlar">
                      {changes.map((change) => (
                        <li key={change.name} className={change.kind === 'Delete' ? 'removed' : ''}>{describeChange(change)}</li>
                      ))}
                    </ul>
                  )
                  : hasColumns && <small className="muted">Bütünü değişiyor sayılır, kullanan herkes etkilenir.</small>}
              </div>
              {canChange && editing !== asset.id && (
                <div className="actions">
                  {hasColumns && (
                    <button type="button" disabled={busy} aria-label={`Kolonları seç: ${asset.name}`} onClick={() => setEditing(asset.id)}>
                      {changes.length > 0 ? 'Kolonları değiştir' : 'Kolon seç'}
                    </button>
                  )}
                  <button type="button" disabled={busy} aria-label={`Çıkar: ${asset.name}`} onClick={() => onRemove(asset.id)}>Çıkar</button>
                </div>
              )}
            </div>
            {canChange && editing === asset.id && (
              <ColumnChangesForm asset={asset} busy={busy}
                onCancel={() => setEditing(null)}
                onSave={(next) => { onSaveColumns(asset.id, next); setEditing(null) }} />
            )}
          </li>
        )
      })}
    </ul>
  )
}
