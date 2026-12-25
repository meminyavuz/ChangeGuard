import { useEffect, useId, useState } from 'react'
import { Link } from 'react-router'
import { ApiError, type QueryFile, type Team, type UsageImport, type UsagePreview } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { ScriptImport } from '../components/ScriptImport'
import { firstDecision, isComplete, toUserDecision, UserDecisionRow, type Decision } from '../components/UserDecisions'
import { useLoad } from '../hooks'
import { formatShortDay } from '../labels'
import script from '../postgres-queries.sql?raw'
import { readQueries } from '../schema'
import { useSession } from '../session'

const problem = (reason: unknown) => reason instanceof ApiError && reason.status === 409
  ? 'Yeni servislerden birinin adı katalogda zaten var. “Katalogdaki servis” ile onu seç.'
  : (reason as Error).message

/** Learns from the queries of a database which service uses which columns. */
export function QueryImportPage() {
  return (
    <>
      <p><Link to="/catalog">← Katalog</Link></p>
      <h1>Hangi servis hangi kolonu kullanıyor?</h1>
      <ScriptImport script={script} scriptName="changeguard-queries.sql" output="queries.json" needs="PostgreSQL 14 ve üstü" read={readQueries}
        explanation={(
          <>
            <p>
              PostgreSQL'in <code>pg_stat_statements</code> eklentisi çalışan sorguları sayar. Betik oradan hangi kullanıcının hangi
              kolonları kullandığını çıkarır. <strong>Sorguların kendisi dosyaya yazılmaz.</strong>
            </p>
            <p className="muted">
              Eklenti açık olmalı ve betiği çalıştıran kullanıcı <code>pg_read_all_stats</code> yetkisine sahip olmalı. Her servisin
              veritabanına kendi kullanıcısıyla bağlanması gerekir.
            </p>
          </>
        )}>
        {(file) => <Review file={file} />}
      </ScriptImport>
    </>
  )
}

function Review({ file }: { file: QueryFile }) {
  const { request } = useSession()
  const teams = useLoad<Team[]>('/api/assets/teams')
  const [database, setDatabase] = useState(file.database)
  const [preview, setPreview] = useState<{ database: string; plan: UsagePreview } | null>(null)
  const [decisions, setDecisions] = useState<Record<string, Decision | undefined>>({})
  const [result, setResult] = useState<UsageImport | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const teamList = useId()

  useEffect(() => {
    const controller = new AbortController()
    setError(null)
    request<UsagePreview>('/api/usage-imports/preview', { method: 'POST', body: { ...file, database }, signal: controller.signal })
      .then((plan) => {
        setPreview({ database, plan })
        setDecisions(Object.fromEntries(plan.users.map((user) => [user.name, firstDecision(user)])))
      })
      .catch((reason) => { if (!controller.signal.aborted) setError(problem(reason)) })
    return () => controller.abort()
  }, [request, file, database])

  async function save(plan: UsagePreview) {
    setBusy(true)
    setError(null)
    try {
      const users = plan.users.map((user) => toUserDecision(user.name, decisions[user.name]!))
      setResult(await request<UsageImport>('/api/usage-imports', { method: 'POST', body: { ...file, database, users } }))
    } catch (reason) {
      setError(problem(reason))
    }
    setBusy(false)
  }

  if (result) return <Result result={result} />
  if (!preview) return error ? <ErrorMessage message={error} /> : <p role="status">Katalogla karşılaştırılıyor…</p>

  const { plan } = preview
  if (plan.databases.length === 0) {
    return <p className="calm">Katalogda henüz veritabanından alınmış tablo yok. Önce <Link to="/catalog/import">tabloları al</Link>, sonra bu dosyayı yükle.</p>
  }

  const isKnown = plan.databases.includes(database)
  const open = plan.users.filter((user) => !isComplete(decisions[user.name])).length
  const days = file.since ? Math.floor((Date.parse(file.takenAt) - Date.parse(file.since)) / 86_400_000) : null
  return (
    <>
      <section className="panel" aria-label="Dosya">
        <label className="database">
          Katalogdaki veritabanı
          <select value={isKnown ? database : ''} onChange={(event) => setDatabase(event.target.value)}>
            {!isKnown && <option value="" disabled>Seç</option>}
            {plan.databases.map((name) => <option key={name}>{name}</option>)}
          </select>
        </label>
        {!isKnown && (
          <p>Dosya <strong>{file.database}</strong> veritabanından alınmış, ama tabloları katalogda bu adla yok. Hangisi olduğunu seç veya önce <Link to="/catalog/import">tablolarını al</Link>.</p>
        )}
        {days !== null && (
          <p>
            Sorgu kaydı <strong>{formatShortDay(file.since!)}</strong> – <strong>{formatShortDay(file.takenAt)}</strong> arasını kapsıyor.
          </p>
        )}
        {days !== null && days < 35 && (
          <p className="notice">Bu {days === 0 ? 'bir günden kısa' : `yalnızca ${days} gün`}. Ayda veya yılda bir çalışan işler görünmeyebilir, o yüzden daha sonra yeniden yükle.</p>
        )}
        {file.evictions > 0 && (
          <p className="notice">Yer dolduğu için az çalışan sorguların bir kısmı kayıttan atılmış. <code>pg_stat_statements.max</code> ayarını büyütürsen sonraki dosya daha eksiksiz olur.</p>
        )}
        {isKnown && plan.missingTables.length > 0 && (
          <details>
            <summary>{plan.missingTables.length} tablo katalogda yok ve atlanacak</summary>
            <p className="muted">{plan.missingTables.join(', ')}. Bunlar da gerekliyse önce <Link to="/catalog/import">tabloları yeniden al</Link>.</p>
          </details>
        )}
      </section>
      {error && <ErrorMessage message={error} />}
      {isKnown && plan.users.length === 0 && <p className="calm">Bu dosyada katalogdaki tabloları kullanan bir sorgu yok.</p>}
      {isKnown && plan.users.length > 0 && (
        <>
          <h2 className="asked">Bu veritabanı kullanıcıları kim?</h2>
          <p className="muted">Bir kez söylemen yeter, sonraki yüklemede hatırlanır.</p>
          <datalist id={teamList}>{teams.data?.map((team) => <option key={team.name} value={team.name} />)}</datalist>
          <ul className="rows">
            {plan.users.map((user) => (
              <UserDecisionRow key={user.name} user={user} decision={decisions[user.name]} teamList={teamList}
                onDecide={(decision) => setDecisions({ ...decisions, [user.name]: decision })} />
            ))}
          </ul>
          <div className="save-bar">
            <p>{open > 0 ? `${open} kullanıcı için karar ver.` : 'Hazır. Kaydedene kadar katalogda hiçbir şey değişmez.'}</p>
            <button type="button" className="primary" disabled={busy || open > 0 || preview.database !== database} onClick={() => save(plan)}>
              {busy ? 'Kaydediliyor…' : 'Kataloğa kaydet'}
            </button>
          </div>
        </>
      )}
    </>
  )
}

function Result({ result }: { result: UsageImport }) {
  return (
    <section className="panel secret" aria-label="Sonuç">
      <h2 role="status">Katalog güncellendi</h2>
      <p>{result.addedDependencies} yeni bağlantı ve {result.addedColumns} yeni kolon kullanımı kaydedildi.</p>
      {result.services.length > 0 && (
        <ul className="found">
          {result.services.map((service) => <li key={service.id}><Link className="button" to={`/catalog/${service.id}`}>{service.name}</Link></li>)}
        </ul>
      )}
      <p className="muted">Hangi kolonu kimin kullandığını tablonun sayfasında görürsün.</p>
    </section>
  )
}
