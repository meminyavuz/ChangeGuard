import { useState, type FormEvent } from 'react'
import { ApiError, type ApiClient } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { Icon } from '../components/Icon'
import { useAction, useLoad } from '../hooks'
import { clientPermissions, formatDate } from '../labels'
import { useSession } from '../session'

/** Only kept in the memory of this page. The service cannot show the secret again. */
type Secret = { clientId: string; name: string; secret: string }

export function ClientsPage() {
  const { request } = useSession()
  const { data, error, reload } = useLoad<ApiClient[]>('/api/clients')
  const action = useAction(reload)
  const [secret, setSecret] = useState<Secret | null>(null)
  const [adding, setAdding] = useState(false)
  const [asking, setAsking] = useState<{ id: string; what: 'renew' | 'delete' } | null>(null)

  const add = (name: string, permissions: string[]) => action.run(async () => {
    try {
      const created = await request<{ id: string; name: string; secret: string }>('/api/clients', { method: 'POST', body: { name, permissions } })
      setSecret({ clientId: created.id, name: created.name, secret: created.secret })
      setAdding(false)
    } catch (reason) {
      throw reason instanceof ApiError && reason.status === 409 ? new Error('Bu adda bir makine hesabı zaten var.') : reason
    }
  })
  const renew = (client: ApiClient) => action.run(async () => {
    setAsking(null)
    const renewed = await request<{ secret: string }>(`/api/clients/${client.id}/secret`, { method: 'POST' })
    setSecret({ clientId: client.id, name: client.name, secret: renewed.secret })
  })
  const remove = (client: ApiClient) => action.run(async () => {
    setAsking(null)
    await request(`/api/clients/${client.id}`, { method: 'DELETE' })
    setSecret((shown) => shown?.clientId === client.id ? null : shown)
  })

  return (
    <>
      <div className="title">
        <h1>Makine hesapları</h1>
        {!adding && <button type="button" className="button primary" onClick={() => setAdding(true)}><Icon name="plus" /> Makine hesabı aç</button>}
      </div>
      <p className="muted">CI gibi programlar ChangeGuard'a bu hesaplarla bağlanır.</p>
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {action.error && <ErrorMessage message={action.error} />}
      {secret && <SecretPanel key={secret.secret} {...secret} onClose={() => setSecret(null)} />}
      {adding && <ClientForm busy={action.busy} onSave={add} onCancel={() => setAdding(false)} />}
      {!error && !data && <p role="status">Yükleniyor…</p>}
      {data?.length === 0 && !adding && <p className="calm">Henüz makine hesabı yok. İlkini açıp bir ekibin CI'ını bağlayabilirsin.</p>}
      <ul className="rows">
        {data?.map((client) => (
          <li key={client.id}>
            <div className="row">
              <span className="mark"><Icon name="machine" /></span>
              <div className="grow">
                <h2>{client.name}</h2>
                <span className="muted">
                  {client.permissions.map((permission) => clientPermissions[permission]?.name ?? permission).join(', ')}
                </span>
                <small className="muted"><time dateTime={client.createdAt}>{formatDate(client.createdAt)}</time> tarihinde açıldı</small>
              </div>
              <div className="actions">
                <button type="button" aria-label={`Anahtarı yenile: ${client.name}`} disabled={action.busy}
                  onClick={() => setAsking({ id: client.id, what: 'renew' })}>Anahtarı yenile</button>
                <button type="button" aria-label={`Sil: ${client.name}`} disabled={action.busy}
                  onClick={() => setAsking({ id: client.id, what: 'delete' })}>Sil</button>
              </div>
            </div>
            {asking?.id === client.id && (
              <div className="notice">
                <p>
                  {asking.what === 'renew'
                    ? 'Yeni bir gizli anahtar üretilsin mi? Eski anahtar hemen geçersiz olur, CI yenisini alana kadar bağlanamaz.'
                    : 'Bu hesap silinsin mi? CI bir daha bağlanamaz. Yönettiği varlıklar katalogda kalır, onları başka bir hesaba devredebilirsin.'}
                </p>
                <p className="actions">
                  <button type="button" className="danger" disabled={action.busy}
                    onClick={() => asking.what === 'renew' ? renew(client) : remove(client)}>
                    {asking.what === 'renew' ? 'Evet, yenile' : 'Evet, sil'}
                  </button>
                  <button type="button" onClick={() => setAsking(null)}>Vazgeç</button>
                </p>
              </div>
            )}
          </li>
        ))}
      </ul>
    </>
  )
}

function SecretPanel({ clientId, name, secret, onClose }: Secret & { onClose: () => void }) {
  return (
    <section className="panel secret" aria-label="Gizli anahtar">
      <h2>{name} için bağlantı bilgileri</h2>
      <p><strong>Gizli anahtar yalnızca şimdi görünür.</strong> CI sisteminin gizli ayarlarına kaydet, dosyaya veya commit'e yazma.</p>
      <Copyable name="CHANGEGUARD_CLIENT_ID" value={clientId} />
      <Copyable name="CHANGEGUARD_CLIENT_SECRET" value={secret} />
      <button type="button" onClick={onClose}>Kaydettim, kapat</button>
    </section>
  )
}

function Copyable({ name, value }: { name: string; value: string }) {
  const [state, setState] = useState<'idle' | 'copied' | 'failed'>('idle')

  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setState('copied')
    } catch {
      setState('failed')
    }
  }

  return (
    <div className="copyable">
      <small>{name}</small>
      <code>{value}</code>
      <button type="button" aria-label={`Kopyala: ${name}`} onClick={copy}>{state === 'copied' ? 'Kopyalandı' : 'Kopyala'}</button>
      {state === 'failed' && <small role="status">Kopyalanamadı, elle seçip kopyala.</small>}
    </div>
  )
}

function ClientForm({ busy, onSave, onCancel }: {
  busy: boolean
  onSave: (name: string, permissions: string[]) => void
  onCancel: () => void
}) {
  const [missing, setMissing] = useState(false)

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const permissions = form.getAll('permission').map(String)
    setMissing(permissions.length === 0)
    if (permissions.length > 0) onSave(String(form.get('name')), permissions)
  }

  return (
    <form className="panel" onSubmit={submit}>
      <div className="field">
        <label htmlFor="client-name">Ad</label>
        <input id="client-name" name="name" maxLength={100} pattern="[a-z0-9][a-z0-9\-]*" title="Küçük harf, rakam ve tire kullan."
          placeholder="stok-ci" autoComplete="off" required autoFocus aria-describedby="client-name-help" />
        <small id="client-name-help" className="muted">Küçük harf (a-z), rakam ve tire. Denetim kayıtlarında bu ad görünür.</small>
      </div>
      <fieldset>
        <legend>Ne yapabilsin? Sonradan değiştirilemez.</legend>
        {Object.entries(clientPermissions).map(([key, { name, detail }]) => (
          <label key={key} className="check">
            <input type="checkbox" name="permission" value={key} />
            <span>{name}<small className="muted">{detail}</small></span>
          </label>
        ))}
      </fieldset>
      {missing && <ErrorMessage message="En az bir izin seç." />}
      <div className="actions">
        <button type="submit" className="primary" disabled={busy}>Hesabı aç</button>
        <button type="button" onClick={onCancel}>Vazgeç</button>
      </div>
    </form>
  )
}
