import { cleanup, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const user = tokenFor('ayse@example.com')
const admin = tokenFor('admin@example.com', { roles: ['User', 'Admin'] })

const asset = (id: string, name: string, changes: object = {}) =>
  ({ id, name, type: 'Service', ownerTeam: 'Depo', managedByClientId: null, dependentCount: 0, ...changes })
const table = asset('t', 'Stok tablosu', { type: 'Table', dependentCount: 1 })
const service = asset('s', 'Stok servisi')
const database = asset('d', 'Depo veritabanı', { type: 'Database' })

const pageOf = (items: object[], totalCount = items.length) => () => json({ items, page: 1, pageSize: 24, totalCount })
const teams = () => json([{ name: 'Depo', assetCount: 2 }, { name: 'Satış', assetCount: 1 }])
const noImpact = () => json({ risk: 'Low', affectedAssetCount: 0, affectedTeamCount: 0, affectedAssets: [], missingAssets: [] })
const noContent = () => new Response(null, { status: 204 })

/** The page of one asset. The lists can change between two requests. */
const assetPage = (item: object, uses: () => object[], usedBy: () => object[]) => ({
  'GET /api/assets/t': () => json(item),
  'GET /api/assets/t/dependencies': () => json(uses()),
  'GET /api/assets/t/dependents': () => json(usedBy()),
  'GET /api/assets/t/impact': noImpact,
  'GET /api/assets/t/columns': () => json({ columns: [], unknownUsers: [] }),
  'GET /api/clients': () => json([]),
  'GET /api/assets/teams': teams,
})

const click = (name: string | RegExp) => userEvent.click(screen.getByRole('button', { name }))
const list = async (name: RegExp) => within(await screen.findByRole('region', { name }))

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('catalog is searched and filtered', async () => {
  serve({
    'GET /api/assets/teams': teams,
    'GET /api/assets?page=1&pageSize=24': pageOf([table, service], 30),
    'GET /api/assets?page=2&pageSize=24': pageOf([database], 30),
    'GET /api/assets?page=1&pageSize=24&type=Table': pageOf([table]),
    'GET /api/assets?page=1&pageSize=24&type=Table&ownerTeam=Depo': pageOf([asset('x', 'Raf tablosu', { type: 'Table', managedByClientId: 'c' })]),
    'GET /api/assets?page=1&pageSize=24&search=fax&type=Table&ownerTeam=Depo': pageOf([]),
  })
  open('/catalog', user)

  expect((await screen.findByRole('link', { name: 'Stok tablosu' })).getAttribute('href')).toBe('/catalog/t')
  expect(screen.getByText('1 varlık kullanıyor')).toBeTruthy()
  expect(screen.getByText('Kimse kullanmıyor')).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'Varlık ekle' })).toBeNull()

  await click('Sonraki')
  expect(await screen.findByText('Depo veritabanı')).toBeTruthy()
  await click('Tablo')
  expect(await screen.findByText('Stok tablosu')).toBeTruthy()
  await userEvent.selectOptions(screen.getByLabelText('Ekip'), 'Depo')
  expect(await screen.findByText('Raf tablosu')).toBeTruthy()
  expect(screen.getByText('CI yönetiyor')).toBeTruthy()
  await userEvent.type(screen.getByLabelText('Adında ara'), 'fax')
  expect(await screen.findByText('Bu filtreye uyan varlık yok.')).toBeTruthy()
})

test('user walks from asset to asset, but cannot change anything', async () => {
  serve({
    ...assetPage(table, () => [database], () => [service]),
    'GET /api/assets/s': () => json(service),
    'GET /api/assets/s/dependencies': () => json([table]),
    'GET /api/assets/s/dependents': () => json([]),
    'GET /api/assets/s/impact': noImpact,
  })
  open('/catalog/t', user)

  expect((await list(/^Kullandıkları/)).getByRole('link', { name: /Depo veritabanı/ })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Bununla talep aç' }).getAttribute('href')).toBe('/change-requests/new?asset=t')
  for (const name of ['Düzenle', 'Sil', 'Bağlantıları düzenle']) expect(screen.queryByRole('button', { name })).toBeNull()

  await userEvent.click((await list(/^Kullananlar/)).getByRole('link', { name: /Stok servisi/ }))

  expect(await screen.findByRole('heading', { level: 1, name: 'Stok servisi' })).toBeTruthy()
  expect((await list(/^Kullananlar/)).getByText('Kimse kullanmıyor')).toBeTruthy()
})

test('long list of users is shortened', async () => {
  const many = Array.from({ length: 30 }, (_, index) => asset(`u${index}`, `Kullanan ${index}`))
  serve(assetPage(table, () => [], () => many))
  open('/catalog/t', user)

  const usedBy = await list(/^Kullananlar/)
  expect(usedBy.getAllByRole('link')).toHaveLength(8)
  await click('22 varlık daha')
  expect(usedBy.getAllByRole('link')).toHaveLength(30)
})

test('missing connections are not shown as none', async () => {
  serve({ ...assetPage(table, () => [], () => []), 'GET /api/assets/t/dependents': () => new Response(null, { status: 503 }) })
  open('/catalog/t', user)

  expect((await screen.findByRole('alert')).textContent).toContain('cevap veremiyor')
  expect(screen.queryByText('Kimse kullanmıyor')).toBeNull()
})

test('asset that does not exist is explained', async () => {
  serve({})
  open('/catalog/t', user)

  expect((await screen.findByRole('alert')).textContent).toContain('Bu varlık katalogda yok')
})

test('admin adds an asset', async () => {
  let taken = true
  const changes = serve({
    ...assetPage(table, () => [], () => []),
    'GET /api/assets?page=1&pageSize=24': pageOf([]),
    'POST /api/assets': () => taken ? new Response(null, { status: 409 }) : json(table, 201),
  })
  open('/catalog', admin)
  await userEvent.click(await screen.findByRole('link', { name: 'Varlık ekle' }))

  await userEvent.type(screen.getByLabelText('Ad'), 'Stok tablosu')
  await userEvent.selectOptions(screen.getByLabelText('Tür'), 'Tablo')
  await userEvent.type(screen.getByLabelText('Sorumlu ekip'), 'Depo')
  await click('Kataloğa ekle')
  expect((await screen.findByRole('alert')).textContent).toContain('Aynı türde ve adda bir varlık zaten var')
  expect(screen.getByLabelText('Ad')).toHaveProperty('value', 'Stok tablosu')

  taken = false
  await click('Kataloğa ekle')
  expect(await screen.findByRole('heading', { level: 1, name: 'Stok tablosu' })).toBeTruthy()
  expect(changes[1]).toEqual({ call: 'POST /api/assets', body: { name: 'Stok tablosu', type: 'Table', ownerTeam: 'Depo' } })
})

test('only an admin can add an asset', () => {
  serve({})
  open('/catalog/new', user)

  expect(screen.getByText(/Yönetici rolü gerekir/)).toBeTruthy()
  expect(screen.queryByLabelText('Ad')).toBeNull()
})

test('admin edits an asset that a pipeline manages, and is warned', async () => {
  let current: object = { ...table, managedByClientId: 'c' }
  const changes = serve({
    ...assetPage(table, () => [], () => []),
    'GET /api/assets/t': () => json(current),
    'PUT /api/assets/t': (body) => { current = { ...current, ...body }; return noContent() },
  })
  open('/catalog/t', admin)
  await userEvent.click(await screen.findByRole('button', { name: 'Düzenle' }))
  expect(screen.getByText(/sonraki eşitlemede geri dönebilir/)).toBeTruthy()

  await userEvent.clear(screen.getByLabelText('Sorumlu ekip'))
  await userEvent.type(screen.getByLabelText('Sorumlu ekip'), 'Satış')
  await click('Kaydet')

  expect(await screen.findAllByText(/Tablo, Satış/)).not.toHaveLength(0)
  expect(screen.queryByLabelText('Ad')).toBeNull()
  expect(changes).toEqual([{ call: 'PUT /api/assets/t', body: { name: 'Stok tablosu', type: 'Table', ownerTeam: 'Satış' } }])
})

test('admin connects and disconnects assets in both directions', async () => {
  let uses: object[] = [database]
  let usedBy: object[] = []
  const changes = serve({
    ...assetPage(table, () => uses, () => usedBy),
    'GET /api/assets?pageSize=10&search=stok': pageOf([table, service]),
    'DELETE /api/assets/t/dependencies/d': () => { uses = []; return noContent() },
    'PUT /api/assets/s/dependencies/t': () => { usedBy = [service]; return noContent() },
  })
  open('/catalog/t', admin)
  await userEvent.click(await screen.findByRole('button', { name: 'Bağlantıları düzenle' }))

  await click('Bağlantıyı kaldır: Depo veritabanı')
  expect(await (await list(/^Kullandıkları/)).findByText('Hiçbir şeyi kullanmıyor')).toBeTruthy()

  await click('Bunu kullanan')
  await userEvent.type(screen.getByLabelText('Varlık ara'), 'stok')
  await userEvent.click(await screen.findByRole('button', { name: 'Ekle: Stok servisi' }))
  expect(await (await list(/^Kullananlar/)).findByRole('link', { name: /Stok servisi/ })).toBeTruthy()
  // An asset cannot use itself, so it is not offered.
  expect(screen.queryByRole('button', { name: 'Ekle: Stok tablosu' })).toBeNull()
  expect(changes.map((change) => change.call)).toEqual(['DELETE /api/assets/t/dependencies/d', 'PUT /api/assets/s/dependencies/t'])
})

test('asset in use cannot be deleted, and the page says who uses it', async () => {
  const changes = serve(assetPage(table, () => [], () => [service]))
  open('/catalog/t', admin)
  await list(/^Kullananlar/)

  await click('Sil')

  expect(screen.getByRole('alert').textContent).toContain('Stok servisi')
  expect(screen.queryByRole('button', { name: 'Evet, sil' })).toBeNull()
  expect(changes).toEqual([])
})

test('admin deletes an unused asset after a question', async () => {
  const changes = serve({
    ...assetPage(table, () => [], () => []),
    'GET /api/assets?page=1&pageSize=24': pageOf([]),
    'DELETE /api/assets/t': noContent,
  })
  open('/catalog/t', admin)
  await list(/^Kullananlar/)

  await click('Sil')
  expect(changes).toEqual([])
  await click('Evet, sil')

  expect(await screen.findByText('Stok tablosu katalogdan silindi.')).toBeTruthy()
  expect(changes.map((change) => change.call)).toEqual(['DELETE /api/assets/t'])
})
