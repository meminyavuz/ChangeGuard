import { Link, Navigate, useSearchParams } from 'react-router'
import type { Notification, NotificationPage } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { FollowedTeams } from '../components/FollowedTeams'
import { Icon, type IconName } from '../components/Icon'
import { Pager } from '../components/Pager'
import { useAction, useLoad } from '../hooks'
import { formatDay, formatTime, notificationText } from '../labels'
import { useSession } from '../session'

const icons: Record<Notification['type'], IconName> = {
  ApprovalStarted: 'approvals', ChangeApproved: 'check', ChangeRejected: 'close',
}

/** Calls onChange when the number of unread notifications changed. */
export function NotificationsPage({ onChange }: { onChange: () => void }) {
  const { request } = useSession()
  const [params, setParams] = useSearchParams()
  const all = params.get('all') === 'true'
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)

  const { data, error, reload } = useLoad<NotificationPage>(
    `/api/notifications?${all ? '' : 'unreadOnly=true&'}page=${page}&pageSize=20`)
  const action = useAction(() => {
    reload()
    onChange()
  })
  const markOne = (id: string) => request(`/api/notifications/${id}/read`, { method: 'PUT' })

  const unread = data?.items.filter((item) => !item.readAt) ?? []
  const days = Map.groupBy(data?.items ?? [], (item) => formatDay(item.createdAt))

  // Everything on the last page was read, so the page is gone.
  if (data?.items.length === 0 && page > 1) return <Navigate to={all ? '?all=true' : '?'} replace />

  return (
    <>
      <div className="title">
        <h1>Bildirimler</h1>
        <div className="choice" role="group" aria-label="Göster">
          <button type="button" aria-pressed={!all} onClick={() => setParams({})}>Okunmamış</button>
          <button type="button" aria-pressed={all} onClick={() => setParams({ all: 'true' })}>Hepsi</button>
        </div>
      </div>
      <div className="with-side">
        <div>
          {error && <ErrorMessage message={error.message} onRetry={reload} />}
          {action.error && <ErrorMessage message={action.error} />}
          {!error && !data && <p role="status">Yükleniyor…</p>}
          {data?.items.length === 0 && (
            <p className="calm">
              {all ? 'Henüz bildirimin yok.' : 'Okunmamış bildirimin yok.'} Takip ettiğin ekipleri etkileyen talepler ve
              kendi taleplerinin sonucu burada görünür.
            </p>
          )}
          {unread.length > 0 && (
            <p>
              <button type="button" disabled={action.busy} onClick={() => action.run(() =>
                request('/api/notifications/read', { method: 'PUT', body: { ids: unread.map((item) => item.id) } }))}>
                <Icon name="check" /> {data!.totalCount > data!.items.length ? 'Bu sayfadakileri' : 'Hepsini'} okundu işaretle
              </button>
            </p>
          )}
          {[...days].map(([day, items]) => (
            <section key={day}>
              <h2 className="day">{day}</h2>
              <ul className="notifications">
                {items.map((item) => (
                  <li key={item.id} className={item.readAt ? '' : 'unread'}>
                    <span className={`mark ${item.type}`}><Icon name={icons[item.type]} /></span>
                    <div>
                      <Link to={`/change-requests/${item.changeRequestId}`} onClick={() => {
                        // The user leaves the page, so an error has no place to be shown. It just stays unread.
                        if (!item.readAt) markOne(item.id).then(onChange, () => {})
                      }}>{item.title}</Link>
                      <span className="muted">{notificationText(item)}</span>
                    </div>
                    <time dateTime={item.createdAt}>{formatTime(item.createdAt)}</time>
                    {!item.readAt && (
                      <button type="button" className="plain" title="Okundu işaretle" aria-label={`Okundu işaretle: ${item.title}`}
                        disabled={action.busy} onClick={() => action.run(() => markOne(item.id))}><Icon name="check" /></button>
                    )}
                  </li>
                ))}
              </ul>
            </section>
          ))}
          {data && <Pager list={data} onPage={(next) => setParams({ ...(all && { all: 'true' }), page: String(next) })} />}
        </div>
        <section className="panel" aria-label="Takip ettiğin ekipler">
          <h2>Takip ettiğin ekipler</h2>
          <p className="muted">Bir ekibi seç, onu etkileyen her değişiklikten haberin olsun.</p>
          <FollowedTeams />
        </section>
      </div>
    </>
  )
}
