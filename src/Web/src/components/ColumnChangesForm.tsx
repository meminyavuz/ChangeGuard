import { useState } from 'react'
import type { AssetColumns, ChangedAsset, ColumnChange } from '../api'
import { useLoad } from '../hooks'
import { changeKinds, formatAge } from '../labels'
import { ErrorMessage } from './ErrorMessage'

const Few = 8
const kinds = Object.entries(changeKinds) as [ColumnChange['kind'], string][]

type Props = {
  asset: ChangedAsset
  busy: boolean
  onSave: (changes: ColumnChange[]) => void
  onCancel: () => void
}

/** Chooses what happens to which column, and shows who uses it before anything is saved. */
export function ColumnChangesForm({ asset, busy, onSave, onCancel }: Props) {
  const { data, error, reload } = useLoad<AssetColumns>(`/api/assets/${asset.id}/columns`)
  const [changes, setChanges] = useState(asset.columnChanges ?? [])
  const [search, setSearch] = useState('')
  const [all, setAll] = useState(false)

  if (error) return <ErrorMessage message={`Kolonlar alınamadı. ${error.message}`} onRetry={reload} />
  if (!data) return <p role="status">Kolonlar yükleniyor…</p>

  const isChosen = (name: string) => changes.some((change) => change.name === name)
  const set = (name: string, values: Partial<ColumnChange>) =>
    setChanges(changes.map((change) => change.name === name ? { ...change, ...values } : change))
  const problem = (change: ColumnChange) => problemOf(change, changes, data.columns.map((column) => column.name))

  function usersOf(name: string) {
    const users = data!.columns.find((column) => column.name === name)?.usedBy ?? []
    if (users.length === 0) return data!.unknownUsers.length > 0 ? 'Kimin kullandığı belirsiz' : 'Bilinen kullanan yok'
    return users.map((user) => user.lastSeenAt ? `${user.name} (${formatAge(user.lastSeenAt)})` : user.name).join(', ')
  }

  const free = data.columns.filter((column) =>
    !isChosen(column.name) && column.name.toLowerCase().includes(search.trim().toLowerCase()))
  const shown = all || search ? free : free.slice(0, Few)
  const isComplete = changes.every((change) => !problem(change))

  return (
    <form className="column-form" onSubmit={(event) => {
      event.preventDefault()
      if (isComplete) onSave(changes.map((change) => ({ ...change, newValue: change.kind === 'Delete' ? null : change.newValue!.trim() })))
    }}>
      {data.columns.length === 0 && (
        <p className="muted">Bu tablonun kolonları katalogda yok. Yönetici onları veritabanından alabilir. O zamana kadar tablonun bütünü değişiyor sayılır.</p>
      )}
      {data.unknownUsers.length > 0 && data.columns.length > 0 && (
        <p className="notice">
          Hangi kolonları kullandığı bilinmediği için her durumda etkilenmiş sayılır: {data.unknownUsers.map((user) => user.name).join(', ')}
        </p>
      )}
      {changes.length > 0 && (
        <ul className="rows">
          {changes.map((change) => (
            <li key={change.name} aria-label={change.name}>
              <div className="row">
                <div className="grow">
                  <strong>{change.name}</strong>
                  <small className="muted">{change.dataType} · {usersOf(change.name)}</small>
                </div>
                <div className="choice" role="group" aria-label={`${change.name} kolonuna ne olacak?`}>
                  {kinds.map(([kind, label]) => (
                    <button key={kind} type="button" aria-pressed={change.kind === kind}
                      onClick={() => set(change.name, { kind, newValue: '' })}>{label}</button>
                  ))}
                </div>
                <button type="button" className="plain" aria-label={`Vazgeç: ${change.name}`}
                  onClick={() => setChanges(changes.filter((other) => other !== change))}>×</button>
              </div>
              {change.kind !== 'Delete' && (
                <div className="decided">
                  <label className="inline">{change.kind === 'Rename' ? 'Yeni adı' : 'Yeni türü'}
                    <input value={change.newValue ?? ''} maxLength={change.kind === 'Rename' ? 63 : 200} autoComplete="off" spellCheck={false}
                      placeholder={change.kind === 'Rename' ? change.name : change.dataType}
                      onChange={(event) => set(change.name, { newValue: event.target.value })} />
                  </label>
                  {change.newValue?.trim() && problem(change) && <span className="error-text">{problem(change)}</span>}
                </div>
              )}
              {change.kind === 'Delete' && problem(change) && <span className="error-text">{problem(change)}</span>}
            </li>
          ))}
        </ul>
      )}
      {data.columns.length > 0 && (
        <div className="column-choice">
          <div className="title">
            <strong>{changes.length > 0 ? 'Başka kolon ekle' : 'Hangi kolon değişecek?'}</strong>
            {data.columns.length > Few && (
              <input className="narrow" type="search" aria-label="Kolon ara" placeholder="Kolon ara" value={search}
                onChange={(event) => setSearch(event.target.value)} />
            )}
          </div>
          <div className="chips">
            {shown.map((column) => (
              <button key={column.name} type="button" title={usersOf(column.name)} aria-label={`Kolonu seç: ${column.name}`}
                onClick={() => setChanges([...changes, { name: column.name, dataType: column.dataType, kind: 'Delete', newValue: null }])}>
                {column.name} <span className="muted">{column.dataType}</span>
              </button>
            ))}
            {free.length > shown.length && <button type="button" className="link" onClick={() => setAll(true)}>{free.length - shown.length} kolon daha</button>}
          </div>
          {free.length === 0 && <p className="muted">{search ? 'Bu adda başka kolon yok.' : 'Bütün kolonlar seçildi.'}</p>}
          <p className="muted">
            {data.queriesUntil
              ? 'Sorgu kaydının kapsamadığı sürede çalışan işler görünmez.'
              : 'Servislerin sorguları henüz alınmadı, bu yüzden katalogda yazmayan kullananlar olabilir.'}{' '}
            Yeni kolon eklemek için kolon seçme, gerekçede anlat.
          </p>
        </div>
      )}
      <div className="actions">
        <button type="submit" className="primary" disabled={busy || !isComplete || (data.columns.length === 0 && changes.length === 0)}>
          {changes.length > 0 ? 'Kolonları kaydet' : 'Bütün tablo değişecek'}
        </button>
        <button type="button" onClick={onCancel}>Vazgeç</button>
      </div>
    </form>
  )
}

/** The service checks the same again. */
function problemOf(change: ColumnChange, changes: ColumnChange[], columns: string[]) {
  const value = change.newValue?.trim()
  // The catalog was updated after the column had been chosen.
  if (!columns.includes(change.name)) return 'Bu kolon artık katalogda yok.'
  if (change.kind === 'Delete') return null
  if (!value) return 'Yeni değer gerekir.'
  if (value === (change.kind === 'Rename' ? change.name : change.dataType)) return 'Eskisiyle aynı.'
  if (change.kind !== 'Rename') return null
  const isTaken = columns.some((name) => name === value && !changes.some((other) => other.name === name && other.kind !== 'ChangeType'))
    || changes.some((other) => other !== change && other.kind === 'Rename' && other.newValue?.trim() === value)
  return isTaken ? 'Bu adda başka bir kolon var.' : null
}
