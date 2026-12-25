import { cleanup, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeAll, expect, test, vi } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const user = tokenFor('ayse@example.com', { id: '1' })
const approver = tokenFor('can@example.com', { id: '2', roles: ['User', 'Approver'] })

const pageOf = (items: object[]) => () => json({ items, page: 1, pageSize: 20, totalCount: items.length })
const asset = (id: string, name: string, ownerTeam = 'Depo') => ({ id, name, type: 'Service', ownerTeam })

const request = (id: string, changes: object = {}) => ({
  id, title: `Request ${id}`, reason: 'Unused', ownerId: '1', ownerEmail: 'ayse@example.com', status: 'Submitted',
  createdAt: '2026-12-24T10:00:00Z', updatedAt: '2026-12-24T10:00:00Z', submittedAt: '2026-12-24T10:00:00Z',
  cancelledAt: null, assets: [asset('t', 'Stok tablosu')], ...changes,
})

const approval = (changeRequestId: string, changes: object = {}) => ({
  changeRequestId, title: `Request ${changeRequestId}`, requesterEmail: 'ayse@example.com', risk: 'High', score: 70,
  requiredApprovals: 2, approvalCount: 1, status: 'Pending', startedAt: '2026-12-24T11:00:00Z', ...changes,
})

const impact = {
  risk: 'High', affectedAssetCount: 3, affectedTeamCount: 2, missingAssets: [],
  affectedAssets: [
    { ...asset('s', 'Stok servisi'), level: 1, uses: ['t'] },
    { ...asset('c', 'Sepet servisi', 'Satış'), level: 2, uses: ['s'] },
    { ...asset('o', 'Sipariş servisi', 'Satış'), level: 2, uses: ['s', 'c'] },
  ],
}

const home = {
  'GET /api/assets?pageSize=4': pageOf([asset('t', 'Stok tablosu')]),
  'GET /api/change-requests?mine=true&status=Draft&pageSize=5': pageOf([]),
  'GET /api/change-requests?mine=true&status=Submitted&pageSize=20': pageOf([]),
  'GET /api/change-requests?pageSize=6': pageOf([]),
}

const link = (name: string | RegExp) => screen.findByRole('link', { name })

// jsdom has no layout, so it cannot open a dialog above the page.
beforeAll(() => {
  HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
})

afterEach(() => {
  cleanup()
  sessionStorage.clear()
  vi.unstubAllGlobals()
})

test('impact of an asset is shown before there is a request, and leads to one', async () => {
  const changes = serve({
    ...home,
    'GET /api/assets?pageSize=8&search=stok': pageOf([asset('t', 'Stok tablosu')]),
    'GET /api/assets/t': () => json(asset('t', 'Stok tablosu')),
    'GET /api/assets/t/impact': () => json(impact),
    'POST /api/change-requests': () => json(request('42', { status: 'Draft' }), 201),
    'PUT /api/change-requests/42/assets/t': () => new Response(null, { status: 204 }),
    'GET /api/change-requests/42': () => json(request('42', { status: 'Draft' })),
  })
  open('/', user)

  await userEvent.type(screen.getByLabelText('Değişecek varlığı ara'), 'stok')
  const found = await screen.findByRole('list', { name: 'Bulunan varlıklar' })
  await userEvent.click(within(found).getByRole('button', { name: /Stok tablosu/ }))
  expect(await screen.findByText('3 varlık ve 2 ekip etkilenir.')).toBeTruthy()
  expect(screen.getByText('Yüksek risk')).toBeTruthy()

  await userEvent.click(await link('Bununla talep aç'))
  expect(await screen.findByText('Stok tablosu')).toBeTruthy()
  await userEvent.type(screen.getByLabelText('Başlık'), 'Drop it')
  await userEvent.type(screen.getByLabelText('Gerekçe'), 'Unused')
  await userEvent.click(screen.getByRole('button', { name: 'Taslağı oluştur' }))

  expect(await screen.findByRole('heading', { name: 'Request 42' })).toBeTruthy()
  expect(changes.map((change) => change.call)).toEqual(['POST /api/change-requests', 'PUT /api/change-requests/42/assets/t'])
})

test('asset that cannot be added is reported on the page of the new draft', async () => {
  serve({
    'GET /api/assets/t': () => json(asset('t', 'Stok tablosu')),
    'POST /api/change-requests': () => json(request('42', { status: 'Draft', assets: [] }), 201),
    'PUT /api/change-requests/42/assets/t': () => new Response(null, { status: 503 }),
    'GET /api/change-requests/42': () => json(request('42', { status: 'Draft', assets: [] })),
  })
  open('/change-requests/new?asset=t', user)

  await userEvent.type(screen.getByLabelText('Başlık'), 'Drop it')
  await userEvent.type(screen.getByLabelText('Gerekçe'), 'Unused')
  await userEvent.click(screen.getByRole('button', { name: 'Taslağı oluştur' }))

  expect((await screen.findByRole('alert')).textContent).toContain('Varlık eklenemedi')
})

test('map explains why an asset is affected', async () => {
  serve({ ...home, 'GET /api/assets/t': () => json(asset('t', 'Stok tablosu')), 'GET /api/assets/t/impact': () => json(impact) })
  open('/?asset=t', user)

  await userEvent.click(await screen.findByRole('button', { name: 'Harita' }))
  const map = screen.getByRole('group', { name: 'Etki haritası' })
  // One line for each asset: lines inside a step would not explain anything.
  expect(map.querySelectorAll('path')).toHaveLength(3)

  const order = within(map).getByRole('button', { name: /Sipariş servisi/ })
  await userEvent.click(order)
  expect(order.getAttribute('aria-pressed')).toBe('true')
  expect(screen.getByText('Stok tablosu → Stok servisi → Sipariş servisi')).toBeTruthy()
  expect(within(map).getByRole('button', { name: /Sepet servisi/ }).className).toContain('dim')
  expect(within(map).getByRole('button', { name: /Stok servisi/ }).className).not.toContain('dim')

  await userEvent.click(order)
  await userEvent.unhover(order)
  await userEvent.click(within(screen.getByRole('group', { name: 'Ekibe göre vurgula' })).getByRole('button', { name: /Depo/ }))
  expect(order.className).toContain('dim')
  expect(within(map).getByRole('button', { name: /Stok servisi/ }).className).not.toContain('dim')
})

test('impact from before the map existed is only a list', async () => {
  const old = { ...impact, affectedAssets: impact.affectedAssets.map(({ uses, ...rest }) => rest) }
  serve({ ...home, 'GET /api/assets/t': () => json(asset('t', 'Stok tablosu')), 'GET /api/assets/t/impact': () => json(old) })
  open('/?asset=t', user)

  expect(await screen.findByText('Doğrudan etkilenenler')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Harita' })).toBeNull()
})

test.each([
  [404, 'Bu varlık katalogda yok'],
  [503, 'Etki hesaplanamadı'],
])('impact that fails with %i is not shown as harmless', async (status, message) => {
  serve({
    ...home,
    'GET /api/assets/t': () => json(asset('t', 'Stok tablosu')),
    'GET /api/assets/t/impact': () => new Response(null, { status }),
  })
  open('/?asset=t', user)

  expect((await screen.findByRole('alert')).textContent).toContain(message)
  expect(screen.queryByText(/etkilenen varlık yok/)).toBeNull()
  expect(screen.queryByRole('link', { name: 'Bununla talep aç' })).toBeNull()
})

test('home page lists what the user has to do', async () => {
  serve({
    ...home,
    'GET /api/approvals?awaitingMe=true&pageSize=50': pageOf([approval('7'), approval('8')]),
    // Request 8 was cancelled, so nobody has to decide about it.
    'GET /api/change-requests?status=Submitted&pageSize=50&id=7&id=8': pageOf([request('7')]),
    'GET /api/change-requests?mine=true&status=Draft&pageSize=5': pageOf([request('5', { status: 'Draft', assets: [] })]),
    'GET /api/change-requests?mine=true&status=Submitted&pageSize=20': pageOf([request('3'), request('4')]),
    'GET /api/change-requests?pageSize=6': pageOf([request('4'), request('9', { status: 'Cancelled' })]),
    'GET /api/approvals?pageSize=100&changeRequestId=3&changeRequestId=4': pageOf([approval('4', { status: 'Approved' })]),
  })
  open('/', approver)

  const tasks = within(await screen.findByRole('region', { name: 'Senden beklenenler' }))
  expect((await tasks.findByRole('link', { name: /Request 7.*70\/100, Yüksek risk.*Karar ver/ })).getAttribute('href')).toBe('/change-requests/7')
  expect(await tasks.findByRole('link', { name: /Request 3.*Onayı başlat/ })).toBeTruthy()
  expect(tasks.getByRole('link', { name: /Request 5.*henüz varlık yok.*Devam et/ })).toBeTruthy()
  expect(tasks.getAllByRole('link')).toHaveLength(3)
  expect((await link(/Onayını bekleyenler/)).textContent).toContain('1')

  const recent = within(screen.getByRole('region', { name: 'Son talepler' }))
  expect(recent.getByText('Onaylandı')).toBeTruthy()
  expect(recent.getByText('İptal edildi')).toBeTruthy()
})

test('missing answer is not shown as nothing to do', async () => {
  serve({ ...home, 'GET /api/change-requests?mine=true&status=Submitted&pageSize=20': () => new Response(null, { status: 503 }) })
  open('/', user)

  expect((await screen.findByRole('alert')).textContent).toContain('cevap veremiyor')
  expect(screen.queryByText(/beklenen bir iş yok/)).toBeNull()
})

test('approver sees the waiting requests with the oldest first', async () => {
  serve({
    'GET /api/approvals?awaitingMe=true&pageSize=50': pageOf([approval('8'), approval('7')]),
    'GET /api/change-requests?status=Submitted&pageSize=50&id=8&id=7': pageOf([request('7'), request('8')]),
  })
  open('/approvals', approver)

  expect(await screen.findByRole('link', { name: 'İncele ve karar ver: Request 7' })).toBeTruthy()
  expect(screen.getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent)).toEqual(['Request 7', 'Request 8'])
})

test('user without the role has no approvals', async () => {
  serve({})
  open('/approvals', user)

  expect(screen.getByText(/Onaylayıcı rolü gerekir/)).toBeTruthy()
  expect(screen.queryByRole('link', { name: /Onayını bekleyenler/ })).toBeNull()
})

test('list is filtered and shows the state of the approval', async () => {
  serve({
    'GET /api/change-requests?page=1&pageSize=20': pageOf([request('1'), request('2')]),
    'GET /api/approvals?pageSize=100&changeRequestId=1&changeRequestId=2': pageOf([approval('1')]),
    'GET /api/change-requests?page=1&pageSize=20&status=Draft': pageOf([request('3', { status: 'Draft' })]),
    'GET /api/change-requests?page=1&pageSize=20&status=Draft&mine=true': pageOf([request('4', { status: 'Draft' })]),
    'GET /api/change-requests?page=1&pageSize=20&search=fax&status=Draft&mine=true': pageOf([]),
  })
  open('/change-requests', user)

  expect(await screen.findByText('Onay bekliyor')).toBeTruthy()
  expect(screen.getByText('70/100, Yüksek risk')).toBeTruthy()
  expect(screen.getByText('Onay başlatılmadı')).toBeTruthy()

  await userEvent.click(screen.getByRole('button', { name: 'Taslak' }))
  expect(await screen.findByText('Request 3')).toBeTruthy()
  await userEvent.click(screen.getByLabelText('Yalnızca benimkiler'))
  expect(await screen.findByText('Request 4')).toBeTruthy()
  await userEvent.type(screen.getByLabelText('Başlıkta ara'), 'fax')
  expect(await screen.findByText('Bu filtreye uyan talep yok.')).toBeTruthy()

  // The menu opens the whole list again, and the search field must agree with it.
  await userEvent.click(screen.getByRole('link', { name: 'Talepler' }))
  expect(await screen.findByText('Request 1')).toBeTruthy()
  expect(screen.getByLabelText('Başlıkta ara')).toHaveProperty('value', '')
})

test('quick search finds requests, assets and pages with the keyboard', async () => {
  serve({
    'GET /api/change-requests?pageSize=5&search=stok': pageOf([request('1')]),
    'GET /api/assets?pageSize=5&search=stok': pageOf([asset('t', 'Stok tablosu')]),
    'GET /api/assets/t': () => json(asset('t', 'Stok tablosu')),
    'GET /api/assets/t/impact': () => json(impact),
    'GET /api/assets/t/dependencies': () => json([]),
    'GET /api/assets/t/dependents': () => json([]),
  })
  open('/change-requests/new', user)

  await userEvent.keyboard('{Control>}k{/Control}')
  expect(screen.getAllByRole('option')).toHaveLength(5)
  await userEvent.type(screen.getByRole('combobox'), 'stok')
  expect(await screen.findByRole('option', { name: /Request 1/ })).toBeTruthy()
  expect(screen.getByRole('option', { name: /Request 1/ }).getAttribute('aria-selected')).toBe('true')

  await userEvent.keyboard('{ArrowDown}{Enter}')

  expect(await screen.findByText('3 varlık ve 2 ekip etkilenir.')).toBeTruthy()
  expect(screen.queryByRole('combobox')).toBeNull()
})

test('menu opens and closes on a small screen', async () => {
  serve({})
  open('/change-requests', user)
  const menu = screen.getByRole('button', { name: 'Menü' })

  await userEvent.click(menu)
  expect(menu.getAttribute('aria-expanded')).toBe('true')
  await userEvent.click(screen.getByRole('link', { name: 'Ana sayfa' }))
  expect(menu.getAttribute('aria-expanded')).toBe('false')
})
