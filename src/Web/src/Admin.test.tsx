import { cleanup, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test, vi } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const admin = tokenFor('admin@example.com', { id: 'a', roles: ['Admin', 'User'] })

const pageOf = (items: object[], totalCount = items.length) => json({ items, page: 1, pageSize: 20, totalCount })
const noContent = () => new Response(null, { status: 204 })
const click = (name: string | RegExp) => userEvent.click(screen.getByRole('button', { name }))

const Users = 'GET /api/users?page=1&pageSize=20'
const Clients = 'GET /api/clients'
const Audit = 'GET /api/audit-entries?page=1&pageSize=50'

const ci = { id: 'c', name: 'stok-ci', permissions: ['catalog:sync'], createdAt: '2026-12-01T10:00:00Z' }
const gate = { id: 'g', name: 'yayin-ci', permissions: ['approvals:read'], createdAt: '2026-12-02T10:00:00Z' }

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('only an admin sees the management pages', async () => {
  const requests: string[] = []
  serve({})
  const answer = globalThis.fetch
  vi.stubGlobal('fetch', (path: string, init: RequestInit) => { requests.push(path); return answer(path, init) })
  open('/admin/users', tokenFor('ayse@example.com'))

  expect(await screen.findByText(/yalnızca Yönetici/)).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'Kullanıcılar' })).toBeNull()
  expect(requests.filter((path) => path.startsWith('/api/users'))).toEqual([])
})

test('admin finds a user and gives the approver role', async () => {
  let roles = ['User']
  const ayse = () => ({ id: 'u', email: 'ayse@example.com', roles })
  const changes = serve({
    [Users]: () => pageOf([{ id: 'a', email: 'admin@example.com', roles: ['Admin', 'User'] }, ayse()]),
    [`${Users}&search=ayse`]: () => pageOf([ayse()]),
    [`${Users}&role=Approver`]: () => pageOf([]),
    'PUT /api/users/u/roles/Approver': () => { roles = ['Approver', 'User']; return noContent() },
  })
  open('/admin/users', admin)
  await screen.findByText('ayse@example.com')

  await userEvent.type(screen.getByLabelText('E-postada ara'), 'ayse')
  await expect.poll(() => within(screen.getByRole('main')).queryByText('admin@example.com')).toBeNull()

  const row = within(await screen.findByRole('group', { name: 'ayse@example.com rolleri' }))
  await userEvent.click(row.getByRole('button', { name: 'Onaylayıcı', pressed: false }))

  expect(await row.findByRole('button', { name: 'Onaylayıcı', pressed: true })).toBeTruthy()
  expect(changes.map((change) => change.call)).toEqual(['PUT /api/users/u/roles/Approver'])
  expect(screen.getByText(/yeniden giriş yapınca/)).toBeTruthy()

  await userEvent.clear(screen.getByLabelText('E-postada ara'))
  await screen.findByText('admin@example.com', { selector: 'main *' })
  await userEvent.selectOptions(screen.getByLabelText('Rol'), 'Approver')
  expect(await screen.findByText('Bu filtreye uyan kullanıcı yok.')).toBeTruthy()
})

test('the admin role changes only after a second question', async () => {
  const changes = serve({
    [Users]: () => pageOf([{ id: 'a', email: 'admin@example.com', roles: ['Admin', 'User'] }]),
    'DELETE /api/users/a/roles/Admin': () => json({}, 409),
  })
  open('/admin/users', admin)

  await userEvent.click(await screen.findByRole('button', { name: 'Yönetici' }))
  expect(changes).toEqual([])
  expect(screen.getByText(/Kendi Yönetici rolünü/)).toBeTruthy()
  await click('Vazgeç')
  await click('Yönetici')
  await click('Evet, geri al')

  expect((await screen.findByRole('alert')).textContent).toContain('Son Yönetici')
  expect(changes.map((change) => change.call)).toEqual(['DELETE /api/users/a/roles/Admin'])
})

test('a new machine account shows its secret once', async () => {
  let clients = [ci]
  const changes = serve({
    [Clients]: () => json(clients),
    'POST /api/clients': () => { clients = [ci, gate]; return json({ id: 'g', name: 'yayin-ci', secret: 'only-once' }, 201) },
  })
  const { unmount } = open('/admin/clients', admin)
  expect(await screen.findByText('stok-ci')).toBeTruthy()

  await click('Makine hesabı aç')
  await userEvent.type(screen.getByLabelText('Ad'), 'yayin-ci')
  await click('Hesabı aç')
  expect(screen.getByRole('alert').textContent).toContain('En az bir izin')
  expect(changes).toEqual([])
  await userEvent.click(screen.getByLabelText(/Onay durumunu okuma/))
  await click('Hesabı aç')

  expect(await screen.findByText('only-once')).toBeTruthy()
  // What the pipeline needs besides the secret.
  expect(screen.getByText('g')).toBeTruthy()
  expect(changes).toEqual([{ call: 'POST /api/clients', body: { name: 'yayin-ci', permissions: ['approvals:read'] } }])
  expect(await screen.findByRole('heading', { name: 'yayin-ci' })).toBeTruthy()

  await click('Kaydettim, kapat')
  expect(screen.queryByText('only-once')).toBeNull()
  unmount()
  expect(JSON.stringify({ ...sessionStorage, ...localStorage })).not.toContain('only-once')
})

test('a machine account gets a new secret or is deleted, after a question', async () => {
  let clients = [ci, gate]
  const changes = serve({
    [Clients]: () => json(clients),
    'POST /api/clients/c/secret': () => json({ secret: 'renewed' }),
    'DELETE /api/clients/g': () => { clients = [ci]; return noContent() },
  })
  open('/admin/clients', admin)
  await screen.findByText('stok-ci')

  await click('Anahtarı yenile: stok-ci')
  expect(screen.getByText(/Eski anahtar hemen geçersiz olur/)).toBeTruthy()
  expect(changes).toEqual([])
  await click('Evet, yenile')
  expect(await screen.findByText('renewed')).toBeTruthy()

  await click('Sil: yayin-ci')
  await click('Evet, sil')
  await expect.poll(() => screen.queryByText('yayin-ci')).toBeNull()
  // The secret on the screen belongs to the other account.
  expect(screen.getByText('renewed')).toBeTruthy()
  expect(changes.map((change) => change.call)).toEqual(['POST /api/clients/c/secret', 'DELETE /api/clients/g'])
})

test('an asset is handed over to a machine account and taken back', async () => {
  let managedByClientId: string | null = null
  const changes = serve({
    [Clients]: () => json([ci, gate]),
    'GET /api/assets/t': () => json({ id: 't', name: 'Stok tablosu', type: 'Table', ownerTeam: 'Depo', managedByClientId }),
    'PUT /api/assets/t/client/c': () => { managedByClientId = 'c'; return noContent() },
    'DELETE /api/assets/t/client': () => { managedByClientId = null; return noContent() },
  })
  open('/catalog/t', admin)

  const select = await screen.findByLabelText('Makine hesabı')
  // The other account is not allowed to change the catalog.
  expect(within(select).getAllByRole('option').map((option) => option.textContent)).toEqual(['Seç', 'stok-ci'])
  await userEvent.selectOptions(select, 'stok-ci')
  await click('Devret')

  expect(await screen.findByText('stok-ci', { selector: 'strong' })).toBeTruthy()
  await click('Geri al')
  expect(await screen.findByLabelText('Makine hesabı')).toBeTruthy()
  expect(changes.map((change) => change.call)).toEqual(['PUT /api/assets/t/client/c', 'DELETE /api/assets/t/client'])
})

test('audit entries are readable and can be filtered', async () => {
  const entry = (id: string, type: string, details: object, changes: object = {}) =>
    ({ id, type, actorId: 'a', actorName: 'admin@example.com', occurredAt: '2026-01-05T10:00:00Z', details, ...changes })
  const granted = entry('1', 'role.granted', { userEmail: 'ayse@example.com', role: 'Approver' }, { actorId: null, actorName: 'system' })
  serve({
    [Audit]: () => pageOf([
      granted,
      entry('2', 'asset.updated', {
        assetId: 't', name: 'Stok', type: 'Table', ownerTeam: 'Depo', previous: { name: 'Stok', type: 'Table', ownerTeam: 'Satış' },
      }),
      entry('3', 'approval.decided', { changeRequestId: '42', title: 'Drop Fax', outcome: 'Rejected', comment: 'Rapor bozulur.' }),
      entry('4', 'something.new', { answer: 7 }),
    ]),
    [`${Audit}&type=role.granted`]: () => pageOf([granted]),
    [`${Audit}&actorId=a`]: () => pageOf([entry('5', 'client.created', { clientName: 'stok-ci' })]),
    [`${Audit}&actorId=a&from=${encodeURIComponent(new Date(2026, 0, 5).toISOString())}&to=${encodeURIComponent(new Date(2026, 0, 7).toISOString())}`]:
      () => pageOf([]),
  })
  open('/admin/audit', admin)

  expect(await screen.findByText('ayse@example.com kullanıcısına Onaylayıcı rolünü verdi')).toBeTruthy()
  expect(screen.getByText('Sistem')).toBeTruthy()
  expect(screen.getByText('Ekip: Satış → Depo')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Stok varlığını değiştirdi' }).getAttribute('href')).toBe('/catalog/t')
  expect(screen.getByRole('link', { name: '“Drop Fax” talebini reddetti' }).getAttribute('href')).toBe('/change-requests/42')
  expect(screen.getByText('Rapor bozulur.')).toBeTruthy()
  // An event that this page does not know yet is still shown.
  expect(screen.getByText('something.new', { selector: 'div > span' })).toBeTruthy()

  await userEvent.selectOptions(screen.getByLabelText('İşlem'), 'Rol verildi')
  await expect.poll(() => screen.queryByText('Rapor bozulur.')).toBeNull()
  await userEvent.selectOptions(screen.getByLabelText('İşlem'), 'Hepsi')
  await screen.findByText('Rapor bozulur.')

  await userEvent.click(screen.getAllByRole('button', { name: 'admin@example.com' })[0]!)
  expect(await screen.findByText('stok-ci makine hesabını açtı')).toBeTruthy()
  // The last day is included, so the service is asked until the start of the next one.
  open('/admin/audit?actorId=a&from=2026-01-05&to=2026-01-06', admin)
  expect(await screen.findByText('Bu filtreye uyan kayıt yok.')).toBeTruthy()
})
