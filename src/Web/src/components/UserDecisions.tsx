import type { ObservedUser, UserDecision } from '../api'
import { AssetPicker } from './AssetPicker'
import { Icon } from './Icon'

export type Decision =
  | { kind: 'service'; id?: string; name?: string }
  | { kind: 'new'; name: string; ownerTeam: string }
  | { kind: 'none' }

const notServices = ['Table', 'View', 'Database']

/** "order_service" becomes "OrderService". */
const serviceName = (user: string) =>
  user.split(/[^\p{L}\p{N}]+/u).filter(Boolean).map((part) => part[0]!.toUpperCase() + part.slice(1)).join('')

/** What was decided before, or a similar name that the admin has to check. */
export function firstDecision(user: ObservedUser): Decision | undefined {
  const service = user.service ?? user.suggestion
  if (service) return { kind: 'service', ...service }
  return user.isDecided ? { kind: 'none' } : undefined
}

export function isComplete(decision: Decision | undefined): decision is Decision {
  if (decision?.kind === 'service') return Boolean(decision.id)
  if (decision?.kind === 'new') return Boolean(decision.name.trim() && decision.ownerTeam.trim())
  return decision?.kind === 'none'
}

export const toUserDecision = (name: string, decision: Decision): UserDecision => ({
  name,
  ...(decision.kind === 'service' && { assetId: decision.id }),
  ...(decision.kind === 'new' && { newService: { name: decision.name.trim(), ownerTeam: decision.ownerTeam.trim() } }),
})

type Props = { user: ObservedUser; decision: Decision | undefined; teamList: string; onDecide: (decision: Decision) => void }

/** Asks which service a database user is. */
export function UserDecisionRow({ user, decision, teamList, onDecide }: Props) {
  const isSuggestion = user.suggestion && decision?.kind === 'service' && decision.id === user.suggestion.id
  return (
    <li aria-label={user.name}>
      <div className="row">
        <span className="mark"><Icon name={isComplete(decision) ? 'check' : 'users'} /></span>
        <div className="grow">
          <strong>{user.name}</strong>
          <small className="muted">{user.tables.length} tablo kullanıyor</small>
        </div>
        <div className="choice" role="group" aria-label={`${user.name} nedir?`}>
          <button type="button" aria-pressed={decision?.kind === 'service'}
            onClick={() => onDecide({ kind: 'service', ...(user.service ?? user.suggestion) })}>Katalogdaki servis</button>
          <button type="button" aria-pressed={decision?.kind === 'new'}
            onClick={() => onDecide({ kind: 'new', name: serviceName(user.name), ownerTeam: '' })}>Yeni servis</button>
          <button type="button" aria-pressed={decision?.kind === 'none'} onClick={() => onDecide({ kind: 'none' })}>Servis değil</button>
        </div>
      </div>
      {decision?.kind === 'service' && decision.id && (
        <p className="decided">
          <strong>{decision.name}</strong>
          {isSuggestion && <span className="badge pending">Ada göre öneri, kontrol et</span>}
          <button type="button" className="link" onClick={() => onDecide({ kind: 'service' })}>Değiştir</button>
        </p>
      )}
      {decision?.kind === 'service' && !decision.id && (
        <AssetPicker chosen={[]} busy={false} accept={(asset) => !notServices.includes(asset.type)}
          onAdd={(asset) => onDecide({ kind: 'service', id: asset.id, name: asset.name })} />
      )}
      {decision?.kind === 'new' && (
        <div className="filters decided">
          <label className="inline">Servisin adı
            <input value={decision.name} maxLength={200} onChange={(event) => onDecide({ ...decision, name: event.target.value })} /></label>
          <label className="inline">Sorumlu ekip
            <input value={decision.ownerTeam} maxLength={100} list={teamList} autoComplete="off" onChange={(event) => onDecide({ ...decision, ownerTeam: event.target.value })} /></label>
        </div>
      )}
      {decision?.kind === 'none' && <p className="muted decided">Yönetici veya elle bağlanan biri. Kullandığı kolonlar kaydedilmez.</p>}
      <details>
        <summary>Hangi tabloları ve kolonları?</summary>
        <ul className="used">
          {user.tables.map((table) => (
            <li key={table.assetId}>
              <strong>{table.name}</strong>{table.columns.length > 0 && `: ${table.columns.join(', ')}`}
              {table.unknown && <span className="badge pending">Bütün kolonları okuyor olabilir</span>}
            </li>
          ))}
        </ul>
      </details>
    </li>
  )
}
