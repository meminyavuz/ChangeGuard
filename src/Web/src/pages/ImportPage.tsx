import { useEffect, useId, useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { ApiError, type ChangedRelation, type SchemaFile, type SchemaImport, type Team } from '../api'
import { Copyable } from '../components/Copyable'
import { ErrorMessage } from '../components/ErrorMessage'
import { AssetIcon, Icon } from '../components/Icon'
import { useDebounced, useLoad } from '../hooks'
import script from '../postgres-schema.sql?raw'
import { isToolTable, keyOf, readSchema, teamOf, toRequest } from '../schema'
import { useSession } from '../session'

const ScriptName = 'changeguard-schema.sql'
const Command = `psql -XAtq -h SUNUCU -U KULLANICI -d VERITABANI -f ${ScriptName} -o schema.json`

function problem(reason: unknown) {
  if (reason instanceof ApiError && reason.fields.includes('DuplicateNames')) {
    return 'İki tablonun adı yalnızca büyük/küçük harfle ayrılıyor. Katalog bunları aynı ad sayar, bu yüzden dosya alınamadı.'
  }
  if (reason instanceof ApiError && reason.status === 409) {
    return 'Katalogda bu adlardan birini kullanan başka bir varlık var veya katalog az önce değişti. Dosyayı yeniden seç.'
  }
  return (reason as Error).message
}

/** Brings the tables and columns of a database into the catalog: run a script, choose its file, check, save. */
export function ImportPage() {
  const [file, setFile] = useState<SchemaFile | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [reading, setReading] = useState(0)

  async function choose(chosen: File | undefined) {
    if (!chosen) return
    setError(null)
    setFile(null)
    try {
      setFile(await readSchema(chosen))
      setReading((count) => count + 1)
    } catch (reason) {
      setError((reason as Error).message)
    }
  }

  return (
    <>
      <p><Link to="/catalog">← Katalog</Link></p>
      <h1>Tabloları veritabanından al</h1>
      {!file && (
        <section className="panel" aria-label="Betiği çalıştır">
          <h2><span className="step">1</span> Betiği kendi veritabanında çalıştır</h2>
          <p>
            Yalnızca tablo, view, kolon ve foreign key adlarını okur. Verilerine dokunmaz ve veritabanı şifren ChangeGuard'a gelmez.
          </p>
          <p>
            <a className="button" download={ScriptName} href={`data:text/plain;charset=utf-8,${encodeURIComponent(script)}`}>
              <Icon name="file" /> Betiği indir
            </a>
          </p>
          <Copyable name="İndirdiğin klasörde çalıştır (PostgreSQL 12 ve üstü)" value={Command} />
          <details>
            <summary>Betiğin içinde ne var?</summary>
            <pre className="script">{script}</pre>
          </details>
        </section>
      )}
      <section className="panel" aria-label="Dosyayı seç">
        <h2>{!file && <span className="step">2</span>} {file ? 'Başka bir dosya seç' : 'Çıkan dosyayı seç'}</h2>
        <label className={file ? 'drop small' : 'drop'}>
          <Icon name="file" />
          <span><strong>schema.json</strong> dosyasını buraya bırak veya seçmek için tıkla</span>
          <input type="file" accept=".json,application/json" aria-label="Dosya" onChange={(event) => {
            choose(event.target.files?.[0])
            // The same file can be chosen again after it was changed.
            event.target.value = ''
          }} />
        </label>
        {error && <ErrorMessage message={error} />}
      </section>
      {file && <Review key={reading} file={file} />}
    </>
  )
}

function Review({ file }: { file: SchemaFile }) {
  const { request } = useSession()
  const teams = useLoad<Team[]>('/api/assets/teams')
  const [database, setDatabase] = useState(file.database)
  const [preview, setPreview] = useState<{ database: string; plan: SchemaImport } | null>(null)
  const [skipped, setSkipped] = useState(() => new Set(file.relations.filter((relation) => isToolTable(relation.name)).map(keyOf)))
  const [schemaTeams, setSchemaTeams] = useState<Record<string, string>>({})
  const [tableTeams, setTableTeams] = useState<Record<string, string>>({})
  const [result, setResult] = useState<SchemaImport | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const settled = useDebounced(database.trim())
  const teamList = useId()

  useEffect(() => {
    if (!settled) return
    const controller = new AbortController()
    setError(null)
    request<SchemaImport>('/api/schema-imports/preview', { method: 'POST', body: { ...file, database: settled }, signal: controller.signal })
      .then((plan) => setPreview({ database: settled, plan }))
      .catch((reason) => { if (!controller.signal.aborted) setError(problem(reason)) })
    return () => controller.abort()
  }, [request, file, settled])

  // An answer about another name must not be saved under this one.
  const plan = preview?.database === database.trim() ? preview.plan : null
  const rows = plan?.created.map(({ table, ...relation }) => ({ ...relation, key: keyOf({ schema: relation.schema, name: table }), table })) ?? []
  const chosen = rows.filter((row) => !skipped.has(row.key))
  // Only new tables can be left out. A known one would look as if it was deleted from the database.
  const left = new Set(rows.filter((row) => skipped.has(row.key)).map((row) => row.key))
  const withoutTeam = chosen.filter((row) => !teamOf({ schema: row.schema, name: row.table }, { schemaTeams, tableTeams })).length
  const leftUsages = file.usages.filter((usage) =>
    left.has(keyOf(usage)) || left.has(keyOf({ schema: usage.usesSchema, name: usage.usesName }))).length

  async function save() {
    setBusy(true)
    setError(null)
    try {
      setResult(await request<SchemaImport>('/api/schema-imports', {
        method: 'POST', body: toRequest(file, { database: database.trim(), skipped: left, schemaTeams, tableTeams }),
      }))
    } catch (reason) {
      setError(problem(reason))
    }
    setBusy(false)
  }

  if (result) return <Result result={result} database={database.trim()} />

  const { schema, name } = file.relations[0]!
  const nothingToDo = plan && chosen.length + plan.changed.length + plan.updatedDependencies + plan.removedDependencies
    + plan.addedDependencies - leftUsages === 0
  return (
    <>
      <section className="panel" aria-label="Veritabanı">
        <label className="database">
          Veritabanının katalogdaki adı
          <input value={database} maxLength={63} onChange={(event) => setDatabase(event.target.value)} />
        </label>
        <p className="muted">
          Tablolar <code>{[database.trim() || '…', ...(schema === 'public' ? [] : [schema]), name].join('.')}</code> gibi görünecek. Aynı adlı iki veritabanın varsa
          (örneğin test ve canlı) buraya farklı adlar yaz. Güncellerken hep aynı adı kullan.
        </p>
        {error && <ErrorMessage message={error} />}
        {!error && !plan && database.trim() && <p role="status">Katalogla karşılaştırılıyor…</p>}
        {plan && (
          <dl className="figures">
            <Figure value={chosen.length} name="yeni tablo ve view" />
            <Figure value={chosen.reduce((sum, row) => sum + row.columnCount, 0)} name="yeni tablolardaki kolon" />
            <Figure value={plan.addedDependencies - leftUsages} name="yeni bağlantı" />
            {plan.updatedDependencies > 0 && <Figure value={plan.updatedDependencies} name="kolonları değişen bağlantı" warn />}
            {plan.removedDependencies > 0 && <Figure value={plan.removedDependencies} name="kaldırılacak bağlantı" warn />}
            <Figure value={plan.changed.length} name="değişen" warn />
            <Figure value={plan.missing.length} name="artık veritabanında yok" warn />
            <Figure value={plan.unchangedCount} name="aynı kalan" />
          </dl>
        )}
      </section>
      {plan && (
        <>
          <Missing plan={plan} />
          <Changed relations={plan.changed} />
          <datalist id={teamList}>{teams.data?.map((team) => <option key={team.name} value={team.name} />)}</datalist>
          {[...Map.groupBy(rows, (row) => row.schema)].map(([schema, tables]) => (
            <NewTables key={schema} schema={schema} rows={tables} skipped={skipped} teamList={teamList}
              team={schemaTeams[schema] ?? ''} onTeam={(team) => setSchemaTeams({ ...schemaTeams, [schema]: team })}
              tableTeams={tableTeams} onTableTeam={(key, team) => setTableTeams({ ...tableTeams, [key]: team })}
              onSkip={(keys, skip) => {
                const next = new Set(skipped)
                keys.forEach((key) => skip ? next.add(key) : next.delete(key))
                setSkipped(next)
              }} />
          ))}
          <div className="save-bar">
            {nothingToDo
              ? <p>Katalog zaten güncel, kaydedilecek bir şey yok.</p>
              : (
                <>
                  <p>{withoutTeam > 0 ? `${withoutTeam} tablonun sorumlu ekibini yaz.` : 'Hazır. Kaydedene kadar katalogda hiçbir şey değişmez.'}</p>
                  <button type="button" className="primary" disabled={busy || withoutTeam > 0} onClick={save}>
                    {busy ? 'Kaydediliyor…' : 'Kataloğa kaydet'}
                  </button>
                </>
              )}
          </div>
        </>
      )}
    </>
  )
}

const Figure = ({ value, name, warn }: { value: number; name: string; warn?: boolean }) => (
  <div className={warn && value > 0 ? 'warn' : ''}><dt>{name}</dt><dd>{value.toLocaleString('tr-TR')}</dd></div>
)

type Row = { key: string; schema: string; table: string; type: string; columnCount: number }

const Many = 50

function NewTables({ schema, rows, skipped, onSkip, team, onTeam, tableTeams, onTableTeam, teamList }: {
  schema: string
  rows: Row[]
  skipped: Set<string>
  onSkip: (keys: string[], skip: boolean) => void
  team: string
  onTeam: (team: string) => void
  tableTeams: Record<string, string>
  onTableTeam: (key: string, team: string) => void
  teamList: string
}) {
  const [search, setSearch] = useState('')
  const [all, setAll] = useState(false)
  const found = rows.filter((row) => row.table.toLowerCase().includes(search.trim().toLowerCase()))
  const shown = all ? found : found.slice(0, Many)
  const chosenCount = rows.filter((row) => !skipped.has(row.key)).length

  return (
    <section className="panel" aria-label={`${schema} şeması`}>
      <div className="title">
        <h2>{schema} <span className="muted">{chosenCount} / {rows.length} yeni</span></h2>
        <label className="inline">
          Sorumlu ekip
          <input value={team} maxLength={100} list={teamList} autoComplete="off" placeholder="Hepsi için" onChange={(event) => onTeam(event.target.value)} />
        </label>
      </div>
      {rows.length > 8 && (
        <div className="filters">
          <input className="narrow" type="search" aria-label={`${schema} içinde ara`} placeholder="Tablo ara" value={search} onChange={(event) => setSearch(event.target.value)} />
          <button type="button" onClick={() => onSkip(found.map((row) => row.key), false)}>{search ? 'Bulunanları seç' : 'Hepsini seç'}</button>
          <button type="button" onClick={() => onSkip(found.map((row) => row.key), true)}>{search ? 'Bulunanları bırak' : 'Hiçbirini seçme'}</button>
        </div>
      )}
      <ul className="import-rows">
        {shown.map((row) => {
          const isSkipped = skipped.has(row.key)
          return (
            <li key={row.key} className={isSkipped ? 'skipped' : ''}>
              <label className="check">
                <input type="checkbox" checked={!isSkipped} onChange={() => onSkip([row.key], !isSkipped)} />
                <AssetIcon type={row.type} />
                <span>{row.table} <small className="muted">{row.columnCount} kolon{isToolTable(row.table) && ', migration aracının tablosu'}</small></span>
              </label>
              {!isSkipped && (
                <input value={tableTeams[row.key] ?? ''} maxLength={100} list={teamList} autoComplete="off" aria-label={`${row.table} ekibi`}
                  placeholder={team || 'Ekip'} onChange={(event) => onTableTeam(row.key, event.target.value)} />
              )}
            </li>
          )
        })}
      </ul>
      {found.length === 0 && <p className="muted">Bu adda yeni tablo yok.</p>}
      {found.length > shown.length && <button type="button" onClick={() => setAll(true)}>{found.length - shown.length} tablo daha</button>}
    </section>
  )
}

function Changed({ relations }: { relations: ChangedRelation[] }) {
  if (relations.length === 0) return null
  return (
    <section className="panel" aria-label="Değişenler">
      <h2>Değişenler <span className="muted">{relations.length}</span></h2>
      <ul className="import-rows">
        {relations.map((relation) => (
          <li key={relation.assetId}>
            <Link to={`/catalog/${relation.assetId}`} target="_blank">{relation.name}</Link>
            <span className="diff">
              {relation.typeChanged && <span>{relation.type === 'View' ? 'artık bir view' : 'artık bir tablo'}</span>}
              <Names names={relation.addedColumns} sign="+" label="eklendi" className="added" />
              <Names names={relation.removedColumns} sign="−" label="silindi" className="removed" />
              <Names names={relation.changedColumns} sign="~" label="türü değişti" />
            </span>
          </li>
        ))}
      </ul>
    </section>
  )
}

function Names({ names, sign, label, className }: { names: string[]; sign: string; label: string; className?: string }): ReactNode {
  if (names.length === 0) return null
  const rest = names.length - 6
  return <span className={className}>{sign} {names.slice(0, 6).join(', ')}{rest > 0 && ` ve ${rest} kolon daha`} {label}</span>
}

function Missing({ plan }: { plan: SchemaImport }) {
  if (plan.missing.length === 0) return null
  return (
    <section className="notice" aria-label="Artık olmayanlar">
      <p>
        <strong>{plan.missing.length} tablo artık veritabanında yok.</strong> Silinmiş veya adı değişmiş olabilir.
        Katalogdan kendiliğinden silinmez, sayfasından sen karar verirsin:
      </p>
      <ul>{plan.missing.map((asset) => <li key={asset.id}><Link to={`/catalog/${asset.id}`} target="_blank">{asset.name}</Link></li>)}</ul>
    </section>
  )
}

function Result({ result, database }: { result: SchemaImport; database: string }) {
  return (
    <>
      <section className="panel secret" aria-label="Sonuç">
        <h2 role="status">Katalog güncellendi</h2>
        <p>
          {result.created.length} tablo ve view eklendi, {result.changed.length} tanesi güncellendi,{' '}
          {result.addedDependencies} bağlantı kuruldu{result.removedDependencies > 0 && `, ${result.removedDependencies} bağlantı kaldırıldı`}.
        </p>
        <p className="muted">Bu tabloları hangi servislerin kullandığı veritabanının yapısında yazmaz. Onu servis sayfalarından veya CI ile eklersin.</p>
        <Link to={`/catalog?search=${encodeURIComponent(`${database}.`)}`} className="button primary">Tabloları gör</Link>
      </section>
      <Missing plan={result} />
    </>
  )
}
