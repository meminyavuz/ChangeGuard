import { cleanup, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const user = tokenFor('ayse@example.com')

const notification = (id: string, changes: object = {}) => ({
  id, type: 'ApprovalStarted', changeRequestId: '42', title: `Request ${id}`, teams: ['Depo', 'Satış'],
  createdAt: new Date().toISOString(), readAt: null, ...changes,
})
const pageOf = (items: object[], unreadCount: number, totalCount = items.length) =>
  json({ items, page: 1, pageSize: 20, totalCount, unreadCount })
const noContent = () => new Response(null, { status: 204 })

const Count = 'GET /api/notifications?unreadOnly=true&pageSize=1'
const Unread = 'GET /api/notifications?unreadOnly=true&page=1&pageSize=20'
const teams = () => json([{ name: 'Depo', assetCount: 2 }, { name: 'Satış', assetCount: 1 }])
const base = {
  [Count]: () => pageOf([], 0),
  [Unread]: () => pageOf([], 0),
  'GET /api/assets/teams': teams,
  'GET /api/team-subscriptions': () => json([]),
}

const click = (name: string | RegExp) => userEvent.click(screen.getByRole('button', { name }))

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('notifications say what happened, and opening one marks it as read', async () => {
  const changes = serve({
    ...base,
    [Count]: () => pageOf([], 3),
    [Unread]: () => pageOf([
      notification('1'),
      notification('2', { type: 'ChangeApproved', teams: [] }),
      notification('3', { type: 'ChangeRejected', teams: ['Depo'], createdAt: '2026-01-05T10:00:00Z' }),
    ], 3),
    'PUT /api/notifications/1/read': noContent,
  })
  open('/notifications', user)

  expect(await screen.findByText('Depo ve Satış ekiplerini etkiliyor, onaya sunuldu')).toBeTruthy()
  expect(screen.getByText('Talebin onaylandı')).toBeTruthy()
  expect(screen.getByText('Depo ekibini etkileyen talep reddedildi')).toBeTruthy()
  expect(screen.getByRole('heading', { name: 'Bugün' })).toBeTruthy()
  expect(screen.getByRole('heading', { name: /5 Ocak/ })).toBeTruthy()
  expect((await screen.findByRole('link', { name: /Bildirimler/ })).textContent).toContain('3')

  await userEvent.click(screen.getByRole('link', { name: 'Request 1' }))

  expect(changes.map((change) => change.call)).toEqual(['PUT /api/notifications/1/read'])
  expect(await screen.findByText('Kayıt bulunamadı.')).toBeTruthy()
})

test('everything on the page is marked as read at once', async () => {
  let unread = [notification('1'), notification('2')]
  const changes = serve({
    ...base,
    [Count]: () => pageOf([], unread.length),
    [Unread]: () => pageOf(unread, unread.length),
    'GET /api/notifications?page=1&pageSize=20': () => pageOf([notification('1', { readAt: '2026-12-25T10:00:00Z' })], 0),
    'PUT /api/notifications/read': () => { unread = []; return noContent() },
  })
  open('/notifications', user)
  await screen.findByText('Request 1')

  await click('Hepsini okundu işaretle')

  expect(await screen.findByText(/Okunmamış bildirimin yok/)).toBeTruthy()
  expect(changes).toEqual([{ call: 'PUT /api/notifications/read', body: { ids: ['1', '2'] } }])
  expect((await screen.findByRole('link', { name: 'Bildirimler' })).textContent).not.toContain('2')

  await click('Hepsi')
  expect(await screen.findByText('Request 1')).toBeTruthy()
  expect(screen.queryByRole('button', { name: /okundu işaretle/ })).toBeNull()
})

test('one notification can be marked without opening it', async () => {
  let unread = [notification('1'), notification('2')]
  serve({
    ...base,
    [Unread]: () => pageOf(unread, unread.length),
    'PUT /api/notifications/1/read': () => { unread = [unread[1]!]; return noContent() },
  })
  open('/notifications', user)
  await screen.findByText('Request 1')

  await click('Okundu işaretle: Request 1')

  await screen.findByText('Request 2')
  await expect.poll(() => screen.queryByText('Request 1')).toBeNull()
})

test('reading the rest of the last page leads back to the first one', async () => {
  let rest = [notification('21')]
  serve({
    ...base,
    [Unread]: () => pageOf([notification('1')], 20, 20),
    'GET /api/notifications?unreadOnly=true&page=2&pageSize=20': () =>
      json({ items: rest, page: 2, pageSize: 20, totalCount: 20 + rest.length, unreadCount: 20 + rest.length }),
    'PUT /api/notifications/read': () => { rest = []; return noContent() },
  })
  open('/notifications?page=2', user)

  await userEvent.click(await screen.findByRole('button', { name: 'Bu sayfadakileri okundu işaretle' }))

  expect(await screen.findByText('Request 1')).toBeTruthy()
})

test('user follows and leaves teams', async () => {
  let followed = [{ id: 'f', team: 'DEPO' }, { id: 'g', team: 'Eski ekip' }]
  const changes = serve({
    ...base,
    'GET /api/team-subscriptions': () => json(followed),
    'POST /api/team-subscriptions': ({ team }) => { followed = [...followed, { id: 'n', team }]; return json({ id: 'n', team }, 201) },
    'DELETE /api/team-subscriptions/f': () => { followed = followed.filter((item) => item.id !== 'f'); return noContent() },
  })
  open('/notifications', user)

  const group = within(await screen.findByRole('group', { name: 'Ekipler' }))
  const team = (name: string) => group.getByRole('button', { name })
  // Followed teams stay visible when they have no asset anymore.
  expect(group.getAllByRole('button').map((button) => button.textContent)).toEqual(['Depo', 'Eski ekip', 'Satış'])
  expect(team('Depo').getAttribute('aria-pressed')).toBe('true')

  await userEvent.click(team('Satış'))
  await expect.poll(() => team('Satış').getAttribute('aria-pressed')).toBe('true')
  await userEvent.click(team('Depo'))
  await expect.poll(() => team('Depo').getAttribute('aria-pressed')).toBe('false')
  expect(changes).toEqual([
    { call: 'POST /api/team-subscriptions', body: { team: 'Satış' } },
    { call: 'DELETE /api/team-subscriptions/f', body: undefined },
  ])
})

test('unknown subscriptions are not shown as not followed', async () => {
  serve({ ...base, 'GET /api/team-subscriptions': () => new Response(null, { status: 503 }) })
  open('/notifications', user)

  expect((await screen.findByRole('alert')).textContent).toContain('cevap veremiyor')
  expect(screen.queryByRole('group', { name: 'Ekipler' })).toBeNull()
})

test('team is followed from the page of its asset', async () => {
  let followed: object[] = []
  serve({
    ...base,
    'GET /api/assets/t': () => json({ id: 't', name: 'Stok tablosu', type: 'Table', ownerTeam: 'Depo' }),
    'GET /api/team-subscriptions': () => json(followed),
    'POST /api/team-subscriptions': ({ team }) => { followed = [{ id: 'n', team }]; return json({ id: 'n', team }, 201) },
  })
  open('/catalog/t', user)

  await userEvent.click(await screen.findByRole('button', { name: 'Depo ekibini takip et' }))

  expect(await screen.findByRole('button', { name: 'Depo ekibini takip ediyorsun' })).toBeTruthy()
})
