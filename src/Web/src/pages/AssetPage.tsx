import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import type { Asset, Impact } from '../api'
import { AssetForm, type AssetInput } from '../components/AssetForm'
import { AssetManager } from '../components/AssetManager'
import { AssetPicker } from '../components/AssetPicker'
import { ColumnsPanel } from '../components/ColumnsPanel'
import { ErrorMessage } from '../components/ErrorMessage'
import { FollowTeam } from '../components/FollowedTeams'
import { AssetIcon } from '../components/Icon'
import { ImpactPanel } from '../components/ImpactPanel'
import { Neighbors } from '../components/Neighbors'
import { useAction, useLoad } from '../hooks'
import { assetProblem, assetTypeName } from '../labels'
import { useSession } from '../session'

export function AssetPage() {
  const { id } = useParams()
  const url = `/api/assets/${encodeURIComponent(id!)}`
  const { data, error, reload } = useLoad<Asset>(url)

  return (
    <>
      <p><Link to="/catalog">← Katalog</Link></p>
      {error && (error.status === 404
        ? <ErrorMessage message="Bu varlık katalogda yok. Silinmiş olabilir." />
        : <ErrorMessage message={error.message} onRetry={reload} />)}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data && <Details key={data.id} asset={data} url={url} reload={reload} />}
    </>
  )
}

// The roles here only decide which buttons are visible. The service checks every action itself.
function Details({ asset, url, reload }: { asset: Asset; url: string; reload: () => void }) {
  const { request, user } = useSession()
  const navigate = useNavigate()
  const isAdmin = user!.roles.includes('Admin')
  const [mode, setMode] = useState<'view' | 'edit' | 'connect' | 'delete'>('view')
  const [direction, setDirection] = useState<'uses' | 'usedBy'>('uses')

  const uses = useLoad<Asset[]>(`${url}/dependencies`)
  const usedBy = useLoad<Asset[]>(`${url}/dependents`)
  const impact = useLoad<Impact>(`${url}/impact`)
  const reloadConnections = () => {
    uses.reload()
    usedBy.reload()
    impact.reload()
  }
  const { busy, error, run } = useAction(() => {
    reload()
    reloadConnections()
  })

  const connectionError = uses.error ?? usedBy.error
  const connection = (from: Asset, to: Asset, method: 'PUT' | 'DELETE') =>
    run(() => request(`/api/assets/${from.id}/dependencies/${to.id}`, { method }))

  const save = (input: AssetInput) => run(async () => {
    try {
      await request(url, { method: 'PUT', body: input })
    } catch (reason) {
      throw new Error(assetProblem(reason))
    }
    setMode('view')
  })
  const remove = () => run(async () => {
    await request(url, { method: 'DELETE' })
    navigate('/catalog', { replace: true, state: { deleted: asset.name } })
  })

  return (
    <>
      <div className="title">
        <div className="asset-title">
          <AssetIcon type={asset.type} />
          <div>
            <h1>{asset.name}</h1>
            <p className="muted">{assetTypeName(asset.type)}, {asset.ownerTeam}</p>
          </div>
          {asset.managedByClientId && <span className="badge">CI yönetiyor</span>}
        </div>
        <div className="actions">
          {isAdmin && mode !== 'edit' && <button type="button" onClick={() => setMode('edit')}>Düzenle</button>}
          {isAdmin && usedBy.data && mode !== 'delete' && <button type="button" onClick={() => setMode('delete')}>Sil</button>}
          <Link to={`/change-requests/new?asset=${asset.id}`} className="button primary">Bununla talep aç</Link>
        </div>
      </div>
      <FollowTeam team={asset.ownerTeam} />
      {error && <ErrorMessage message={error} />}

      {mode === 'edit' && (
        <>
          {asset.managedByClientId && (
            <p className="notice">
              Bu varlığı bir CI bağlantısı güncel tutuyor. Elle yaptığın değişiklik sonraki eşitlemede geri dönebilir.
              Adını değiştirirsen eşitleme eski adla yeni bir varlık açar.
            </p>
          )}
          <AssetForm initial={asset} saveLabel="Kaydet" busy={busy} onSave={save} onCancel={() => setMode('view')} />
        </>
      )}
      {mode === 'delete' && usedBy.data && (usedBy.data.length > 0
        ? (
          <div className="notice">
            <p role="alert">
              Bu varlık silinemez, çünkü hâlâ kullanılıyor: {usedBy.data.map((user) => user.name).join(', ')}. Önce bu bağlantıları kaldır.
            </p>
            <p className="actions"><button type="button" onClick={() => setMode('view')}>Tamam</button></p>
          </div>
        )
        : (
          <div className="notice">
            <p><strong>{asset.name}</strong> silinsin mi? Bu geri alınamaz. Onu içeren taleplerin riski artık hesaplanamaz.</p>
            <p className="actions">
              <button type="button" className="danger" disabled={busy} onClick={remove}>Evet, sil</button>
              <button type="button" onClick={() => setMode('view')}>Vazgeç</button>
            </p>
          </div>
        ))}

      <section className="panel" aria-label="Bağlantılar">
        <div className="title">
          <h2>Bağlantılar</h2>
          {isAdmin && uses.data && usedBy.data && (
            <button type="button" onClick={() => setMode(mode === 'connect' ? 'view' : 'connect')}>
              {mode === 'connect' ? 'Bitti' : 'Bağlantıları düzenle'}
            </button>
          )}
        </div>
        {connectionError && <ErrorMessage message={`Bağlantılar alınamadı. ${connectionError.message}`} onRetry={reloadConnections} />}
        {!connectionError && (!uses.data || !usedBy.data) && <p role="status">Yükleniyor…</p>}
        {uses.data && usedBy.data && (
          <>
            <Neighbors asset={asset} uses={uses.data} usedBy={usedBy.data} busy={busy}
              onRemove={mode === 'connect' ? (from, to) => connection(from, to, 'DELETE') : undefined} />
            {mode === 'connect' && (
              <div className="picker">
                <div className="choice" role="group" aria-label="Eklenecek bağlantı">
                  <button type="button" aria-pressed={direction === 'uses'} onClick={() => setDirection('uses')}>Bunun kullandığı</button>
                  <button type="button" aria-pressed={direction === 'usedBy'} onClick={() => setDirection('usedBy')}>Bunu kullanan</button>
                </div>
                <AssetPicker chosen={direction === 'uses' ? uses.data : usedBy.data} without={asset.id} busy={busy}
                  onAdd={(other) => direction === 'uses' ? connection(asset, other, 'PUT') : connection(other, asset, 'PUT')} />
              </div>
            )}
          </>
        )}
      </section>

      {(asset.type === 'Table' || asset.type === 'View') && <ColumnsPanel url={url} />}

      {impact.error && <ErrorMessage message={`Etki hesaplanamadı. ${impact.error.message}`} onRetry={impact.reload} />}
      {!impact.error && !impact.data && <p role="status">Etki hesaplanıyor…</p>}
      {impact.data && <ImpactPanel impact={impact.data} changed={[asset]} title="Değişirse" />}
      {isAdmin && <AssetManager asset={asset} reload={reload} />}
    </>
  )
}
