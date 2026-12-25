import { cleanup, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const admin = tokenFor('admin@example.com', { roles: ['User', 'Admin'] })
const Preview = 'POST /api/schema-imports/preview'
const Save = 'POST /api/schema-imports'

const relation = (name: string, schema = 'public', type = 'Table') =>
  ({ schema, name, type, columns: [{ name: 'Id', dataType: 'uuid' }, { name: 'Email', dataType: 'text' }] })
const usage = (name: string, usesName: string) => ({ schema: 'public', name, usesSchema: 'public', usesName, columns: ['Id'] })
const schema = {
  database: 'shop',
  relations: [relation('invoices', 'billing', 'View'), relation('Customers'), relation('Orders'), relation('__EFMigrationsHistory')],
  usages: [usage('Orders', 'Customers')],
}

const none = { created: [], changed: [], unchangedCount: 0, missing: [], addedDependencies: 0, updatedDependencies: 0, removedDependencies: 0 }
const allNew = (body: typeof schema) => ({
  ...none,
  created: body.relations.map((item) => (
    { schema: item.schema, table: item.name, name: `${body.database}.${item.name}`, type: item.type, columnCount: 2 })),
  addedDependencies: body.usages.length,
})
const teams = { 'GET /api/assets/teams': () => json([{ name: 'Depo', assetCount: 2 }]) }

const choose = async (content: unknown) => userEvent.upload(
  await screen.findByLabelText('Dosya'),
  new File([typeof content === 'string' ? content : JSON.stringify(content)], 'schema.json', { type: 'application/json' }))
const figure = (name: string) => screen.getByText(name).nextElementSibling!.textContent
const saveButton = () => screen.getByRole('button', { name: 'Kataloğa kaydet' }) as HTMLButtonElement

const queries = {
  database: 'shop', since: '2026-01-01T00:00:00Z', takenAt: '2026-06-01T00:00:00Z', evictions: 0, hiddenQueries: 0,
  usages: [{ user: 'order_service', schema: 'public', name: 'Customers', columns: ['Id'], unknown: false }],
}
const PreviewUsage = 'POST /api/usage-imports/preview'
const SaveUsage = 'POST /api/usage-imports'
const observed = (name: string, changes: object = {}) => ({
  name, isDecided: false, service: null, suggestion: null,
  tables: [{ assetId: 'c', name: 'shop.Customers', columns: ['Id', 'Email'], unknown: false }], ...changes,
})
const orders = { id: 'o', name: 'OrderService' }
const planOf = (users: object[], changes: object = {}) => () => json({ databases: ['crm', 'shop'], users, missingTables: [], ...changes })
const rowOf = (name: string) => within(screen.getByRole('listitem', { name }))

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('admin imports a database', async () => {
  const changes = serve({ ...teams, [Preview]: (body) => json(allNew(body)), [Save]: (body) => json(allNew(body)) })
  open('/catalog/import', admin)

  const script = decodeURIComponent((await screen.findByRole('link', { name: 'Betiği indir' })).getAttribute('href')!)
  expect(script).toContain('json_build_object')
  await choose(schema)

  expect(screen.getByText('shop.billing.invoices')).toBeTruthy()
  // The table of the migration tool is left out at first.
  await expect.poll(() => figure('yeni tablo ve view')).toBe('3')
  expect((screen.getByRole('checkbox', { name: /__EFMigrationsHistory/ }) as HTMLInputElement).checked).toBe(false)
  expect(saveButton().disabled).toBe(true)
  const inSchema = (name: string) => within(screen.getByRole('region', { name: `${name} şeması` }))
  await userEvent.type(inSchema('public').getByLabelText('Sorumlu ekip'), 'Satış')
  await userEvent.type(inSchema('billing').getByLabelText('Sorumlu ekip'), 'Finans')
  await userEvent.type(screen.getByLabelText('Orders ekibi'), 'Depo')
  expect(saveButton().disabled).toBe(false)
  await userEvent.click(saveButton())

  expect(await screen.findByText('Katalog güncellendi')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Tabloları gör' }).getAttribute('href')).toBe('/catalog?search=shop.')
  const saved = changes.find((change) => change.call === Save)!.body
  expect(saved.relations.map((item: any) => [item.name, item.ownerTeam]))
    .toEqual([['invoices', 'Finans'], ['Customers', 'Satış'], ['Orders', 'Depo']])
  expect(saved.usages).toHaveLength(1)
})

test('table that is left out takes its connections with it', async () => {
  const changes = serve({ ...teams, [Preview]: (body) => json(allNew(body)), [Save]: () => json(none) })
  open('/catalog/import', admin)
  await choose(schema)

  await expect.poll(() => figure('yeni bağlantı')).toBe('1')
  await userEvent.click(screen.getByRole('checkbox', { name: /Customers/ }))
  expect(figure('yeni bağlantı')).toBe('0')
  for (const input of screen.getAllByLabelText('Sorumlu ekip')) await userEvent.type(input, 'Depo')
  await userEvent.click(saveButton())

  await screen.findByText('Katalog güncellendi')
  const saved = changes.find((change) => change.call === Save)!.body
  expect(saved.relations.map((item: any) => item.name)).toEqual(['invoices', 'Orders'])
  expect(saved.usages).toEqual([])
})

test('database can get another name in the catalog', async () => {
  const changes = serve({ ...teams, [Preview]: (body) => json(allNew(body)) })
  open('/catalog/import', admin)
  await choose(schema)
  await screen.findByRole('checkbox', { name: /Customers/ })

  await userEvent.type(screen.getByLabelText('Veritabanının katalogdaki adı'), '-test')

  // Until the new name is compared, nothing can be saved.
  expect(screen.queryByRole('button', { name: 'Kataloğa kaydet' })).toBeNull()
  expect(await screen.findByRole('checkbox', { name: /Customers/ })).toBeTruthy()
  expect(changes.map((change) => change.body.database)).toEqual(['shop', 'shop-test'])
})

test('second import shows what changed and what is gone', async () => {
  const changes = serve({
    ...teams,
    [Preview]: () => json({
      ...none, unchangedCount: 2, removedDependencies: 3,
      changed: [{ assetId: 'c', name: 'shop.Customers', type: 'Table', typeChanged: false, addedColumns: ['Phone'], removedColumns: ['Fax'], changedColumns: ['Id'] }],
      missing: [{ id: 'l', name: 'shop.Logs', type: 'Table', ownerTeam: 'Depo' }],
    }),
    [Save]: () => json(none),
  })
  open('/catalog/import', admin)
  await choose(schema)

  const changed = within(await screen.findByRole('region', { name: 'Değişenler' }))
  for (const text of ['+ Phone eklendi', '− Fax silindi', '~ Id türü değişti']) expect(changed.getByText(text)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'shop.Logs' }).getAttribute('href')).toBe('/catalog/l')
  expect(figure('kaldırılacak bağlantı')).toBe('3')
  await userEvent.click(saveButton())

  // Known tables are always sent, otherwise they would look deleted.
  await screen.findByText('Katalog güncellendi')
  expect(changes.find((change) => change.call === Save)!.body.relations).toHaveLength(4)
})

test('nothing can be saved when the catalog is up to date', async () => {
  serve({ ...teams, [Preview]: () => json({ ...none, unchangedCount: 4 }) })
  open('/catalog/import', admin)
  await choose(schema)

  expect(await screen.findByText(/Katalog zaten güncel/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Kataloğa kaydet' })).toBeNull()
})

test('wrong files and refused imports are explained', async () => {
  serve({ ...teams, [Preview]: () => json({ errors: { DuplicateNames: ['…'] } }, 400) })
  open('/catalog/import', admin)

  await choose('{"database": "sh')
  expect((await screen.findByRole('alert')).textContent).toContain('betiğin yazdığı dosya değil')
  await choose({ ...schema, relations: [] })
  await expect.poll(() => screen.getByRole('alert').textContent).toContain('tablo bulunamadı')
  await choose(schema)
  await expect.poll(() => screen.getByRole('alert').textContent).toContain('büyük/küçük harfle')
})

test('only an admin can import', async () => {
  serve({})
  open('/catalog/import', tokenFor('ayse@example.com'))

  expect(await screen.findByText('Bu sayfa yalnızca Yönetici içindir.')).toBeTruthy()
})

const tablePage = (columns: () => Response) => ({
  'GET /api/assets/t': () => json({ id: 't', name: 'shop.Customers', type: 'Table', ownerTeam: 'Depo' }),
  'GET /api/assets/t/dependencies': () => json([]),
  'GET /api/assets/t/dependents': () => json([]),
  'GET /api/assets/t/impact': () => json({ risk: 'Low', affectedAssetCount: 0, affectedTeamCount: 0, affectedAssets: [], missingAssets: [] }),
  'GET /api/assets/t/columns': columns,
})

test('columns show who uses them, and who might', async () => {
  serve(tablePage(() => json({
    columns: [
      { name: 'Id', dataType: 'uuid', usedBy: [{ id: 'o', name: 'shop.Orders' }] },
      ...Array.from({ length: 14 }, (_, index) => ({ name: `Field${index}`, dataType: 'text', usedBy: [] })),
    ],
    unknownUsers: [{ id: 's', name: 'Stok servisi' }],
  })))
  open('/catalog/t', tokenFor('ayse@example.com'))

  const panel = within(await screen.findByRole('region', { name: 'Kolonlar' }))
  expect((await panel.findByRole('link', { name: 'shop.Orders' })).getAttribute('href')).toBe('/catalog/o')
  expect(panel.getByText(/her kolonu kullanıyor olabilirler/).textContent).toContain('Stok servisi')
  expect(panel.getAllByText('Belirsiz')).toHaveLength(11)
  expect(panel.getAllByRole('listitem')).toHaveLength(12)
  await userEvent.click(panel.getByRole('button', { name: '3 kolon daha' }))
  expect(panel.getAllByRole('listitem')).toHaveLength(15)
  await userEvent.type(panel.getByLabelText('Kolon ara'), 'field13')
  expect(panel.getAllByRole('listitem')).toHaveLength(1)
})

test('table without known columns says so', async () => {
  serve(tablePage(() => json({ columns: [], unknownUsers: [] })))
  open('/catalog/t', tokenFor('ayse@example.com'))

  expect(await screen.findByText(/Kolonları henüz bilinmiyor/)).toBeTruthy()
})

test('admin says which service every database user is', async () => {
  const changes = serve({
    ...teams,
    [PreviewUsage]: planOf([
      observed('order_service', { suggestion: orders }),
      observed('report', { isDecided: true, service: { id: 'r', name: 'Aylık rapor' } }),
      observed('postgres', { isDecided: true }),
      observed('stock_app', { tables: [{ assetId: 'c', name: 'shop.Customers', columns: [], unknown: true }] }),
      observed('basket'),
    ]),
    'GET /api/assets?pageSize=20&search=sepet': () => json({
      items: [{ id: 'x', name: 'shop.Sepet', type: 'Table', ownerTeam: 'Depo' }, { id: 'b', name: 'Sepet servisi', type: 'Service', ownerTeam: 'Depo' }],
      page: 1, pageSize: 20, totalCount: 2,
    }),
    [SaveUsage]: () => json({ addedDependencies: 3, addedColumns: 5, services: [orders] }),
  })
  open('/catalog/import/queries', admin)
  expect(decodeURIComponent((await screen.findByRole('link', { name: 'Betiği indir' })).getAttribute('href')!)).toContain('pg_stat_statements')
  await choose(queries)

  // A similar name is only a suggestion, and the admin has to notice it.
  expect(await screen.findByText('Ada göre öneri, kontrol et')).toBeTruthy()
  expect(rowOf('report').getByText('Aylık rapor')).toBeTruthy()
  expect(rowOf('stock_app').getByText('Bütün kolonları okuyor olabilir')).toBeTruthy()
  expect(screen.getByText('2 kullanıcı için karar ver.')).toBeTruthy()
  expect(saveButton().disabled).toBe(true)

  await userEvent.click(rowOf('stock_app').getByRole('button', { name: 'Yeni servis' }))
  expect((rowOf('stock_app').getByLabelText('Servisin adı') as HTMLInputElement).value).toBe('StockApp')
  await userEvent.type(rowOf('stock_app').getByLabelText('Sorumlu ekip'), 'Depo')
  await userEvent.click(rowOf('basket').getByRole('button', { name: 'Katalogdaki servis' }))
  await userEvent.type(rowOf('basket').getByLabelText('Varlık ara'), 'sepet')
  await userEvent.click(await rowOf('basket').findByRole('button', { name: 'Ekle: Sepet servisi' }))
  expect(screen.queryByText('shop.Sepet')).toBeNull()
  await userEvent.click(saveButton())

  expect((await screen.findByRole('link', { name: 'OrderService' })).getAttribute('href')).toBe('/catalog/o')
  expect(changes.find((change) => change.call === SaveUsage)!.body.users).toEqual([
    { name: 'order_service', assetId: 'o' }, { name: 'report', assetId: 'r' }, { name: 'postgres' },
    { name: 'stock_app', newService: { name: 'StockApp', ownerTeam: 'Depo' } }, { name: 'basket', assetId: 'b' },
  ])
})

test('short and incomplete query statistics are explained', async () => {
  serve({ ...teams, [PreviewUsage]: planOf([observed('order_service')], { missingTables: ['public.Logs'] }) })
  open('/catalog/import/queries', admin)
  await choose({ ...queries, since: '2026-05-20T00:00:00Z', evictions: 4 })

  expect(await screen.findByText(/yalnızca 12 gün/)).toBeTruthy()
  expect(screen.getByText(/kayıttan atılmış/)).toBeTruthy()
  expect(screen.getByText('1 tablo katalogda yok ve atlanacak')).toBeTruthy()
})

test('file of another database is matched by hand', async () => {
  const changes = serve({ ...teams, [PreviewUsage]: (body) => planOf(body.database === 'crm' ? [observed('order_service')] : [])() })
  open('/catalog/import/queries', admin)
  await choose({ ...queries, database: 'crm_live' })

  expect(await screen.findByText(/tabloları katalogda bu adla yok/)).toBeTruthy()
  await userEvent.selectOptions(screen.getByLabelText('Katalogdaki veritabanı'), 'crm')
  expect(await screen.findByRole('listitem', { name: 'order_service' })).toBeTruthy()
  expect(changes.map((change) => change.body.database)).toEqual(['crm_live', 'crm'])
})

test('tables have to be imported before the queries', async () => {
  serve({ ...teams, [PreviewUsage]: planOf([], { databases: [] }) })
  open('/catalog/import/queries', admin)
  await choose(queries)

  expect((await screen.findByRole('link', { name: 'tabloları al' })).getAttribute('href')).toBe('/catalog/import')
})

test('files with hidden queries and mixed up files are refused', async () => {
  serve(teams)
  open('/catalog/import/queries', admin)
  await choose({ ...queries, hiddenQueries: 3 })
  expect((await screen.findByRole('alert')).textContent).toContain('pg_read_all_stats')
  await choose(schema)
  await expect.poll(() => screen.getByRole('alert').textContent).toContain('tabloların dosyası')

  await userEvent.click(screen.getByRole('link', { name: 'Tablolar ve kolonlar' }))
  await choose(queries)
  await expect.poll(() => screen.getByRole('alert').textContent).toContain('sorguların dosyası')
})

test('column shows when a query last used it', async () => {
  serve(tablePage(() => json({
    columns: [{ name: 'Email', dataType: 'text', usedBy: [{ ...orders, lastSeenAt: new Date(Date.now() - 3 * 86_400_000).toISOString() }] }],
    unknownUsers: [], queriesSince: '2026-01-01T00:00:00Z', queriesUntil: '2026-06-01T00:00:00Z',
  })))
  open('/catalog/t', tokenFor('ayse@example.com'))

  expect(await screen.findByText('3 gün önce')).toBeTruthy()
  expect(screen.getByText(/1 Oca 2026 – 1 Haz 2026 kaydından/)).toBeTruthy()
})
