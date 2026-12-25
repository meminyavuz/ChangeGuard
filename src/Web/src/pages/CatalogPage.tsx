import { Link, useLocation, useSearchParams } from 'react-router'
import type { AssetListItem, Page, Team } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { AssetIcon, Icon } from '../components/Icon'
import { Pager } from '../components/Pager'
import { SearchField } from '../components/SearchField'
import { useLoad } from '../hooks'
import { assetTypeName, assetTypes } from '../labels'
import { useSession } from '../session'

const PageSize = 24

export function CatalogPage() {
  const { user } = useSession()
  const { state } = useLocation()
  // The filters are in the address, so that a filtered list can be bookmarked and "back" works.
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)
  const search = params.get('search') ?? ''
  const type = assetTypes.some(([key]) => key === params.get('type')) ? params.get('type')! : ''
  const ownerTeam = params.get('ownerTeam') ?? ''

  const filters = { ...(search && { search }), ...(type && { type }), ...(ownerTeam && { ownerTeam }) }
  const query = new URLSearchParams({ page: String(page), pageSize: String(PageSize), ...filters })
  const { data, error, reload } = useLoad<Page<AssetListItem>>(`/api/assets?${query}`)
  const teams = useLoad<Team[]>('/api/assets/teams')

  function filter(change: Record<string, string>, replace = false) {
    const next = Object.entries({ ...filters, ...change }).filter(([, value]) => value)
    setParams(Object.fromEntries(next), { replace })
  }

  return (
    <>
      <div className="title">
        <h1>Katalog</h1>
        {user!.roles.includes('Admin') && (
          <div className="actions">
            <Link to="/catalog/import" className="button"><Icon name="database" /> Veritabanından al</Link>
            <Link to="/catalog/new" className="button primary"><Icon name="plus" /> Varlık ekle</Link>
          </div>
        )}
      </div>
      {state?.deleted && <p role="status" className="notice">{state.deleted} katalogdan silindi.</p>}
      <div className="filters">
        <SearchField label="Adında ara" value={search} onSearch={(text) => filter({ search: text }, true)} />
        <label className="inline">
          Ekip
          <select value={ownerTeam} onChange={(event) => filter({ ownerTeam: event.target.value })}>
            <option value="">Hepsi</option>
            {/* Also when the teams cannot be loaded, the chosen one must be visible. */}
            {ownerTeam && !teams.data?.some((team) => team.name === ownerTeam) && <option>{ownerTeam}</option>}
            {teams.data?.map((team) => <option key={team.name} value={team.name}>{team.name} ({team.assetCount})</option>)}
          </select>
        </label>
      </div>
      <div className="chips types" role="group" aria-label="Tür">
        <button type="button" aria-pressed={type === ''} onClick={() => filter({ type: '' })}>Hepsi</button>
        {assetTypes.map(([key, name]) => (
          <button key={key} type="button" aria-pressed={type === key} onClick={() => filter({ type: key })}><AssetIcon type={key} /> {name}</button>
        ))}
      </div>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data?.totalCount === 0 && (
        <p className="calm">
          {Object.keys(filters).length > 0 ? 'Bu filtreye uyan varlık yok.' : 'Katalog henüz boş. Varlıkları Yönetici veya CI bağlantısı ekler.'}
        </p>
      )}
      {data && data.totalCount > 0 && (
        <>
          <p className="muted">{data.totalCount} varlık</p>
          <ul className="catalog">
            {data.items.map((asset) => (
              <li key={asset.id}>
                <AssetIcon type={asset.type} />
                <div>
                  <Link to={`/catalog/${asset.id}`}>{asset.name}</Link>
                  <span className="muted">{assetTypeName(asset.type)}, {asset.ownerTeam}</span>
                  <small className={asset.dependentCount > 0 ? '' : 'muted'}>
                    {asset.dependentCount > 0 ? `${asset.dependentCount} varlık kullanıyor` : 'Kimse kullanmıyor'}
                  </small>
                </div>
                {asset.managedByClientId && <span className="badge">CI yönetiyor</span>}
              </li>
            ))}
          </ul>
          <Pager list={data} onPage={(next) => filter({ page: String(next) })} />
        </>
      )}
    </>
  )
}
