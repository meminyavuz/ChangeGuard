import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const Url = '/api/change-requests/42'
const owner = tokenFor('owner@example.com', { id: '1' })
const approver = tokenFor('approver@example.com', { id: '2', roles: ['User', 'Approver'] })
const other = tokenFor('other@example.com', { id: '3' })

const customers = { id: 'a1', name: 'Customers', type: 'Table' }

const request = (changes: object = {}) => ({
  id: '42', title: 'Drop Fax column', reason: 'Nobody uses it', ownerId: '1', ownerEmail: 'owner@example.com',
  status: 'Draft', createdAt: '2026-12-24T10:00:00Z', updatedAt: '2026-12-24T10:00:00Z',
  submittedAt: null, cancelledAt: null, assets: [customers], ...changes,
})

const impact = {
  risk: 'High', affectedAssetCount: 2, affectedTeamCount: 2, missingAssets: [],
  affectedAssets: [
    { id: 'b', name: 'Billing', type: 'Service', ownerTeam: 'Finance', level: 1 },
    { id: 'c', name: 'Shop', type: 'Application', ownerTeam: 'Web', level: 2 },
  ],
}

const approval = (changes: object = {}) => ({
  ...impact, changeRequestId: '42', title: 'Drop Fax column', requesterId: '1', requesterEmail: 'owner@example.com',
  requiredApprovals: 2, approvalCount: 0, status: 'Pending', startedById: '1', startedByEmail: 'owner@example.com',
  startedAt: '2026-12-24T11:00:00Z', completedAt: null, decisions: [], ...changes,
})

const decision = (outcome: string, comment: string | null, approverId = '2') => ({
  approverId, approverEmail: 'approver@example.com', outcome, comment, decidedAt: '2026-12-24T12:00:00Z',
})

const button = (name: string) => screen.queryByRole('button', { name })
const noContent = () => new Response(null, { status: 204 })

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('user creates a change request and lands on its page', async () => {
  const changes = serve({
    'GET /api/change-requests?page=1&pageSize=20': () => json({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
    'POST /api/change-requests': () => json(request({ assets: [] }), 201),
    [`GET ${Url}`]: () => json(request({ assets: [] })),
  })
  open('/', owner)

  await userEvent.click(await screen.findByRole('link', { name: 'Yeni talep' }))
  await userEvent.type(screen.getByLabelText('Başlık'), 'Drop Fax column')
  await userEvent.type(screen.getByLabelText('Gerekçe'), 'Nobody uses it')
  await userEvent.click(button('Taslağı oluştur')!)

  expect(await screen.findByRole('heading', { name: 'Drop Fax column' })).toBeTruthy()
  expect(changes).toEqual([
    { call: 'POST /api/change-requests', body: { title: 'Drop Fax column', reason: 'Nobody uses it' } },
  ])
  // A request without assets cannot be submitted.
  expect(button('Onaya gönder')).toHaveProperty('disabled', true)
})

test('list leads to the page of a request', async () => {
  serve({
    'GET /api/change-requests?page=1&pageSize=20': () => json({ items: [request()], page: 1, pageSize: 20, totalCount: 1 }),
    [`GET ${Url}`]: () => json(request()),
  })
  open('/change-requests', owner)

  await userEvent.click(await screen.findByRole('link', { name: 'Drop Fax column' }))

  expect(await screen.findByText('Nobody uses it')).toBeTruthy()
})

test('owner searches an asset and adds it to the draft', async () => {
  let assets: object[] = []
  const changes = serve({
    [`GET ${Url}`]: () => json(request({ assets })),
    'GET /api/assets?pageSize=20&search=cust%26': () => json({ items: [{ ...customers, ownerTeam: 'Sales' }], totalCount: 1 }),
    [`PUT ${Url}/assets/a1`]: () => { assets = [customers]; return noContent() },
    [`GET ${Url}/impact`]: () => json(impact),
  })
  open('/change-requests/42', owner)

  await userEvent.type(await screen.findByLabelText('Varlık ara'), 'cust&')
  await userEvent.click(await screen.findByRole('button', { name: 'Ekle: Customers' }))

  expect(await screen.findByRole('button', { name: 'Çıkar: Customers' })).toBeTruthy()
  expect(changes.map((c) => c.call)).toEqual([`PUT ${Url}/assets/a1`])
  // The impact is calculated for the new list.
  expect(await screen.findByText('Yüksek risk')).toBeTruthy()
})

test('impact is shown step by step with its teams', async () => {
  serve({ [`GET ${Url}`]: () => json(request()), [`GET ${Url}/impact`]: () => json(impact) })
  open('/change-requests/42', owner)

  expect(await screen.findByText('Yüksek risk')).toBeTruthy()
  expect(screen.getByText(/2 varlık ve 2 ekip etkilenir/)).toBeTruthy()
  const direct = screen.getByRole('list', { name: 'Doğrudan etkilenenler' })
  expect(within(direct).getByText('Billing')).toBeTruthy()
  expect(within(direct).getByText(/Finance/)).toBeTruthy()
  expect(within(direct).queryByText('Shop')).toBeNull()
  expect(within(screen.getByRole('list', { name: '2. adımda etkilenenler' })).getByText('Shop')).toBeTruthy()
})

const columns = {
  columns: [
    { name: 'Email', dataType: 'text', usedBy: [{ id: 'b', name: 'Billing', lastSeenAt: new Date().toISOString() }] },
    { name: 'Fax', dataType: 'text', usedBy: [] },
  ],
  unknownUsers: [], queriesSince: null, queriesUntil: '2026-12-20T10:00:00Z',
}

test('owner chooses the changed columns and sees who uses them', async () => {
  let current = request()
  const changes = serve({
    [`GET ${Url}`]: () => json(current),
    [`GET ${Url}/impact`]: () => json('columnChanges' in current.assets[0]! ? { ...impact, risk: 'Low', affectedAssetCount: 0, affectedTeamCount: 0, affectedAssets: [] } : impact),
    'GET /api/assets/a1/columns': () => json(columns),
    [`PUT ${Url}/assets/a1/column-changes`]: (body) => {
      current = request({ assets: [{ ...customers, columnChanges: body.changes.map((c: object) => ({ dataType: 'text', ...c })) }] })
      return noContent()
    },
  })
  open('/change-requests/42', owner)

  await userEvent.click(await screen.findByRole('button', { name: 'Kolonları seç: Customers' }))
  await userEvent.click(await screen.findByRole('button', { name: 'Kolonu seç: Fax' }))
  await userEvent.click(button('Kolonu seç: Email')!)
  const email = within(screen.getByRole('listitem', { name: 'Email' }))
  expect(email.getByText(/Billing \(az önce\)/)).toBeTruthy()
  await userEvent.click(email.getByRole('button', { name: 'Adını değiştir' }))
  expect(button('Kolonları kaydet')).toHaveProperty('disabled', true)
  await userEvent.type(email.getByLabelText('Yeni adı'), 'Email')
  expect(email.getByText('Eskisiyle aynı.')).toBeTruthy()
  await userEvent.type(email.getByLabelText('Yeni adı'), 'Address')
  await userEvent.click(button('Kolonları kaydet')!)

  expect(await screen.findByText('Fax silinecek')).toBeTruthy()
  expect(screen.getByText('Email → EmailAddress')).toBeTruthy()
  expect(changes).toEqual([{ call: `PUT ${Url}/assets/a1/column-changes`, body: { changes: [
    { name: 'Fax', kind: 'Delete', newValue: null }, { name: 'Email', kind: 'Rename', newValue: 'EmailAddress' },
  ] } }])
  // The impact is calculated for the new columns.
  expect(await screen.findByText('Düşük risk')).toBeTruthy()
})

test('new name of another column is refused, unless that column goes away', async () => {
  serve({ [`GET ${Url}`]: () => json(request()), [`GET ${Url}/impact`]: () => json(impact), 'GET /api/assets/a1/columns': () => json(columns) })
  open('/change-requests/42', owner)

  await userEvent.click(await screen.findByRole('button', { name: 'Kolonları seç: Customers' }))
  await userEvent.click(await screen.findByRole('button', { name: 'Kolonu seç: Email' }))
  await userEvent.click(button('Adını değiştir')!)
  await userEvent.type(screen.getByLabelText('Yeni adı'), 'Fax')
  expect(screen.getByText('Bu adda başka bir kolon var.')).toBeTruthy()
  await userEvent.click(button('Kolonu seç: Fax')!)

  expect(screen.queryByText('Bu adda başka bir kolon var.')).toBeNull()
  expect(button('Kolonları kaydet')).toHaveProperty('disabled', false)
})

test('impact tells which column is the reason and who is unsure', async () => {
  const fax = { name: 'Fax', dataType: 'text', kind: 'Delete', newValue: null }
  const usage = (columns: object[], unknown: boolean) => ({ level: 1, uses: ['a1'], columnUsages: [{ assetId: 'a1', columns, unknown }] })
  serve({
    [`GET ${Url}`]: () => json(request({ status: 'Submitted', assets: [{ ...customers, columnChanges: [fax] }] })),
    [`GET ${Url}/impact`]: () => json({
      ...impact, missingColumns: [{ assetId: 'a1', assetName: 'Customers', name: 'Telex' }],
      affectedAssets: [
        { ...impact.affectedAssets[0], ...usage([{ name: 'Fax', lastSeenAt: new Date().toISOString() }], false) },
        { ...impact.affectedAssets[1], ...usage([], true) },
      ],
    }),
  })
  open('/change-requests/42', other)

  const item = (name: string) => within(screen.getByRole('link', { name }).closest('li')!)
  // On the map the reason is shown for the chosen asset.
  await userEvent.click(await screen.findByRole('button', { name: /^Billing/ }))
  expect(screen.getByText(/Billing neden etkileniyor/).closest('p')!.textContent).toMatch(/Customers → Billing.*Fax, az önce/)
  await userEvent.click(button('Liste')!)
  expect(item('Billing').getByText(/az önce/)).toBeTruthy()
  expect(item('Billing').queryByText('Kolonları belirsiz')).toBeNull()
  expect(item('Shop').getByText('Kolonları belirsiz')).toBeTruthy()
  expect(screen.getByText(/Telex kolonu artık katalogda yok/)).toBeTruthy()
  expect(screen.getByText('Fax silinecek')).toBeTruthy()
  expect(button('Kolonları seç: Customers')).toBeNull()
})

test('score is shown with the reasons that add up to it', async () => {
  serve({
    [`GET ${Url}`]: () => json(request()),
    [`GET ${Url}/impact`]: () => json({ ...impact, score: 50, reasons: [
      { kind: 'AffectedTeams', count: 2, points: 30 }, { kind: 'ColumnRemoved', count: null, points: 15 }, { kind: 'Newer', count: 1, points: 5 },
    ] }),
  })
  open('/change-requests/42', owner)

  const reasons = within(await screen.findByRole('list', { name: 'Puanın nedenleri' })).getAllByRole('listitem')
  expect(reasons.map((reason) => reason.textContent)).toEqual([
    '2 ekip etkileniyor +30', 'Bir kolon siliniyor veya adı değişiyor +15', 'Başka bir neden +5',
  ])
  expect(screen.getByText('50')).toBeTruthy()
  expect(screen.getByText(/İki onay gerekir/)).toBeTruthy()
})

test('deleted asset makes the unknown risk understandable', async () => {
  serve({
    [`GET ${Url}`]: () => json(request()),
    [`GET ${Url}/impact`]: () => json({
      risk: 'Unknown', affectedAssetCount: 0, affectedTeamCount: 0, affectedAssets: [], missingAssets: [customers],
    }),
  })
  open('/change-requests/42', owner)

  expect(await screen.findByText('Risk bilinmiyor')).toBeTruthy()
  expect(screen.getByText(/Customers artık katalogda yok/)).toBeTruthy()
  expect(screen.getByText(/puan verilmedi. İki onay gerekir/)).toBeTruthy()
})

test('analysis that fails is not shown as harmless', async () => {
  serve({ [`GET ${Url}`]: () => json(request()), [`GET ${Url}/impact`]: () => new Response(null, { status: 503 }) })
  open('/change-requests/42', owner)

  expect((await screen.findByRole('alert')).textContent).toContain('cevap veremiyor')
  expect(screen.queryByText(/etkilenen varlık yok/i)).toBeNull()
})

test('owner submits the draft and starts the approval', async () => {
  let current = request()
  let started = false
  const changes = serve({
    [`GET ${Url}`]: () => json(current),
    [`GET ${Url}/impact`]: () => json(impact),
    [`GET ${Url}/approval`]: () => started ? json(approval()) : new Response(null, { status: 404 }),
    [`POST ${Url}/submit`]: () => { current = request({ status: 'Submitted', submittedAt: '2026-12-24T10:30:00Z' }); return noContent() },
    [`POST ${Url}/approval`]: () => { started = true; return json(approval(), 201) },
  })
  open('/change-requests/42', owner)

  await userEvent.click(await screen.findByRole('button', { name: 'Onaya gönder' }))
  await userEvent.click(await screen.findByRole('button', { name: 'Onayı başlat' }))

  expect(await screen.findByText('Onay bekliyor')).toBeTruthy()
  expect(screen.getByText('0 / 2 onay')).toBeTruthy()
  expect(button('Çıkar: Customers')).toBeNull()
  expect(changes.map((c) => c.call)).toEqual([`POST ${Url}/submit`, `POST ${Url}/approval`])
  // Nobody decides about their own request.
  expect(button('Onayla')).toBeNull()
})

test('approver approves with a comment', async () => {
  let current = approval()
  const changes = serve({
    [`GET ${Url}`]: () => json(request({ status: 'Submitted' })),
    [`GET ${Url}/approval`]: () => json(current),
    [`POST ${Url}/approval/approve`]: () => {
      current = approval({ approvalCount: 1, decisions: [decision('Approved', 'Checked')] })
      return json(current)
    },
  })
  open('/change-requests/42', approver)

  await userEvent.type(await screen.findByLabelText('Açıklama'), 'Checked')
  await userEvent.click(button('Onayla')!)

  expect(await screen.findByText('1 / 2 onay')).toBeTruthy()
  expect(screen.getByText('Checked')).toBeTruthy()
  expect(changes).toEqual([{ call: `POST ${Url}/approval/approve`, body: { comment: 'Checked' } }])
  // Everybody decides once.
  expect(button('Onayla')).toBeNull()
})

test('rejecting needs a reason', async () => {
  let current = approval()
  const changes = serve({
    [`GET ${Url}`]: () => json(request({ status: 'Submitted' })),
    [`GET ${Url}/approval`]: () => json(current),
    [`POST ${Url}/approval/reject`]: () => {
      current = approval({ status: 'Rejected', decisions: [decision('Rejected', 'Too risky')] })
      return json(current)
    },
  })
  open('/change-requests/42', approver)

  await userEvent.click(await screen.findByRole('button', { name: 'Reddet' }))
  expect((await screen.findByRole('alert')).textContent).toContain('gerekçe')
  expect(changes).toEqual([])

  await userEvent.type(screen.getByLabelText('Açıklama'), 'Too risky')
  await userEvent.click(button('Reddet')!)

  expect(await screen.findByText('Too risky')).toBeTruthy()
  expect(changes).toEqual([{ call: `POST ${Url}/approval/reject`, body: { reason: 'Too risky' } }])
})

test('someone else can only read', async () => {
  serve({
    [`GET ${Url}`]: () => json(request({ status: 'Submitted' })),
    [`GET ${Url}/impact`]: () => json(impact),
  })
  open('/change-requests/42', other)

  expect(await screen.findByText('Onay henüz başlatılmadı.')).toBeTruthy()
  for (const name of ['Onayı başlat', 'Onayla', 'Reddet', 'Talebi iptal et', 'Düzenle', 'Onaya gönder']) {
    expect(button(name)).toBeNull()
  }
})

test('conflict is explained and the page shows the current state', async () => {
  let current = request({ status: 'Submitted' })
  serve({
    [`GET ${Url}`]: () => json(current),
    [`GET ${Url}/approval`]: () => json(approval()),
    [`POST ${Url}/approval/approve`]: () => {
      current = request({ status: 'Cancelled', submittedAt: '2026-12-24T10:30:00Z' })
      return new Response(null, { status: 409 })
    },
  })
  open('/change-requests/42', approver)

  await userEvent.click(await screen.findByRole('button', { name: 'Onayla' }))

  expect(await screen.findByText('İptal edildi')).toBeTruthy()
  expect(screen.getByRole('alert').textContent).toContain('az önce değişti')
  expect(button('Onayla')).toBeNull()
})

test('cancelling asks first, and an approved request that was cancelled is not shown as approved', async () => {
  let current = request({ status: 'Submitted', submittedAt: '2026-12-24T10:30:00Z' })
  const changes = serve({
    [`GET ${Url}`]: () => json(current),
    [`GET ${Url}/approval`]: () => json(approval({ status: 'Approved', approvalCount: 2 })),
    [`POST ${Url}/cancel`]: () => { current = { ...current, status: 'Cancelled' }; return noContent() },
  })
  open('/change-requests/42', owner)
  // In the panel of the approval and as the last step of the request.
  expect(await screen.findAllByText('Onaylandı')).toHaveLength(2)

  await userEvent.click(button('Talebi iptal et')!)
  expect(changes).toEqual([])
  await userEvent.click(button('Evet, iptal et')!)

  expect(await screen.findByText(/iptal edildiği için bu onay geçersizdir/)).toBeTruthy()
  expect(screen.queryByText('Onaylandı')).toBeNull()
})

test('owner edits the draft', async () => {
  let current = request()
  const changes = serve({
    [`GET ${Url}`]: () => json(current),
    [`GET ${Url}/impact`]: () => json(impact),
    [`PUT ${Url}`]: (body) => { current = { ...current, ...body }; return noContent() },
  })
  open('/change-requests/42', owner)

  await userEvent.click(await screen.findByRole('button', { name: 'Düzenle' }))
  const title = screen.getByLabelText('Başlık')
  await userEvent.clear(title)
  await userEvent.type(title, 'Drop Telex column')
  await userEvent.click(button('Kaydet')!)

  expect(await screen.findByRole('heading', { name: 'Drop Telex column' })).toBeTruthy()
  expect(changes).toEqual([{ call: `PUT ${Url}`, body: { title: 'Drop Telex column', reason: 'Nobody uses it' } }])
  await waitFor(() => expect(button('Kaydet')).toBeNull())
})

test('request that does not exist is explained', async () => {
  serve({})
  open('/change-requests/42', other)

  expect((await screen.findByRole('alert')).textContent).toContain('Kayıt bulunamadı')
})
