import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { ApiError, type Page, type UserAccount } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { Icon } from '../components/Icon'
import { Pager } from '../components/Pager'
import { SearchField } from '../components/SearchField'
import { useAction, useLoad } from '../hooks'
import { roleNames } from '../labels'
import { useSession } from '../session'

// Every account has the role "User", so there is nothing to choose.
const roles = ['Approver', 'Admin']

export function UsersPage() {
  const { request, user: me } = useSession()
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)
  const search = params.get('search') ?? ''
  const role = roles.includes(params.get('role') ?? '') ? params.get('role')! : ''
  const filters = { ...(search && { search }), ...(role && { role }) }

  const query = new URLSearchParams({ page: String(page), pageSize: '20', ...filters })
  const { data, error, reload } = useLoad<Page<UserAccount>>(`/api/users?${query}`)
  const action = useAction(reload)
  const [asking, setAsking] = useState<string | null>(null)
  const [changed, setChanged] = useState<string | null>(null)

  function filter(change: Record<string, string>, replace = false) {
    setAsking(null)
    setParams(Object.fromEntries(Object.entries({ ...filters, ...change }).filter(([, value]) => value)), { replace })
  }

  function change(user: UserAccount, name: string) {
    setAsking(null)
    setChanged(null)
    void action.run(async () => {
      try {
        await request(`/api/users/${user.id}/roles/${name}`, { method: user.roles.includes(name) ? 'DELETE' : 'PUT' })
      } catch (reason) {
        throw reason instanceof ApiError && reason.status === 409
          ? new Error('Son Yönetici rolü geri alınamaz. Önce başka birine Yönetici rolü ver.')
          : reason
      }
      setChanged(user.email)
    })
  }

  return (
    <>
      <h1>Kullanıcılar</h1>
      <div className="filters">
        <SearchField label="E-postada ara" value={search} onSearch={(text) => filter({ search: text }, true)} />
        <label className="inline">
          Rol
          <select value={role} onChange={(event) => filter({ role: event.target.value })}>
            <option value="">Hepsi</option>
            {roles.map((name) => <option key={name} value={name}>{roleNames[name]}</option>)}
          </select>
        </label>
      </div>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {action.error && <ErrorMessage message={action.error} />}
      {changed && <p role="status" className="notice">{changed} için rol değişti. Bu, kişi yeniden giriş yapınca, en geç 15 dakika içinde geçerli olur.</p>}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data?.totalCount === 0 && <p className="calm">Bu filtreye uyan kullanıcı yok.</p>}
      {data && data.totalCount > 0 && (
        <>
          <p className="muted">{data.totalCount} kullanıcı. Rolü değiştirmek için üstüne bas.</p>
          <ul className="rows">
            {data.items.map((user) => {
              const isAdmin = user.roles.includes('Admin')
              return (
                <li key={user.id}>
                  <div className="row">
                    <span className="avatar" aria-hidden="true">{user.email.charAt(0).toLocaleUpperCase('tr')}</span>
                    <span className="grow">{user.email}{user.id === me!.id && <small className="muted"> (sen)</small>}</span>
                    <div className="chips types" role="group" aria-label={`${user.email} rolleri`}>
                      {roles.map((name) => (
                        <button key={name} type="button" aria-pressed={user.roles.includes(name)} disabled={action.busy}
                          onClick={() => name === 'Admin' ? setAsking(user.id) : change(user, name)}>
                          <Icon name={user.roles.includes(name) ? 'check' : 'plus'} />{roleNames[name]}
                        </button>
                      ))}
                    </div>
                  </div>
                  {asking === user.id && (
                    <div className="notice">
                      <p>
                        {!isAdmin
                          ? <><strong>{user.email}</strong> kataloğu, kullanıcıları ve makine hesaplarını yönetebilsin mi?</>
                          : user.id === me!.id
                            ? 'Kendi Yönetici rolünü geri almak üzeresin. Onu sana yalnızca başka bir Yönetici geri verebilir.'
                            : <><strong>{user.email}</strong> artık Yönetici olmasın mı?</>}
                      </p>
                      <p className="actions">
                        <button type="button" className={isAdmin ? 'danger' : 'primary'} disabled={action.busy} onClick={() => change(user, 'Admin')}>
                          {isAdmin ? 'Evet, geri al' : 'Evet, rolü ver'}
                        </button>
                        <button type="button" onClick={() => setAsking(null)}>Vazgeç</button>
                      </p>
                    </div>
                  )}
                </li>
              )
            })}
          </ul>
          <Pager list={data} onPage={(next) => filter({ page: String(next) })} />
        </>
      )}
    </>
  )
}
