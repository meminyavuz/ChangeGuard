import { useState } from 'react'
import type { ApiClient, Asset } from '../api'
import { useAction, useLoad } from '../hooks'
import { useSession } from '../session'
import { ErrorMessage } from './ErrorMessage'

/** For admins: which pipeline keeps the asset up to date. */
export function AssetManager({ asset, reload }: { asset: Asset; reload: () => void }) {
  const { request } = useSession()
  const clients = useLoad<ApiClient[]>('/api/clients')
  const { busy, error, run } = useAction(reload)
  const [chosen, setChosen] = useState('')

  const manager = clients.data?.find((client) => client.id === asset.managedByClientId)
  const possible = clients.data?.filter((client) => client.permissions.includes('catalog:sync'))
  return (
    <section className="panel" aria-label="Kim güncel tutuyor">
      <h2>Kim güncel tutuyor?</h2>
      {clients.error && <ErrorMessage message={`Makine hesapları alınamadı. ${clients.error.message}`} onRetry={clients.reload} />}
      {error && <ErrorMessage message={error} />}
      {asset.managedByClientId
        ? (
          <>
            <p>
              {manager
                ? <><strong>{manager.name}</strong> bu varlığı ve bağlantılarını kendi reposundan bildiriyor.</>
                : clients.data ? 'Silinmiş bir makine hesabı. Geri alırsan başka bir hesaba devredebilirsin.' : 'Bir CI bağlantısı.'}
            </p>
            <button type="button" disabled={busy} onClick={() => run(() => request(`/api/assets/${asset.id}/client`, { method: 'DELETE' }))}>Geri al</button>
          </>
        )
        : (
          <>
            <p>Yöneticiler, elle. Bir CI bağlantısına devredersen onu ekibin kendi reposu günceller.</p>
            {possible?.length === 0 && <p className="muted">Kataloğu güncelleyebilen bir makine hesabı yok.</p>}
            {possible && possible.length > 0 && (
              <div className="filters">
                <label className="inline">
                  Makine hesabı
                  <select value={chosen} onChange={(event) => setChosen(event.target.value)}>
                    <option value="">Seç</option>
                    {possible.map((client) => <option key={client.id} value={client.id}>{client.name}</option>)}
                  </select>
                </label>
                <button type="button" disabled={busy || !chosen}
                  onClick={() => run(() => request(`/api/assets/${asset.id}/client/${chosen}`, { method: 'PUT' }))}>Devret</button>
              </div>
            )}
          </>
        )}
    </section>
  )
}
