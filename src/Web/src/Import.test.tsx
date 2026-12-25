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
