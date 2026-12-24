import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { SessionProvider } from './session'

const fetchMock = vi.fn<typeof fetch>()

const encode = (value: object) =>
  btoa(String.fromCharCode(...new TextEncoder().encode(JSON.stringify(value))))
    .replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '')

const tokenFor = (email: string, secondsLeft = 900) =>
  `x.${encode({ sub: '1', email, role: 'User', exp: Math.floor(Date.now() / 1000) + secondsLeft })}.x`

const json = (body: unknown, status = 200) => Response.json(body, { status })

const request = (title: string, status = 'Submitted') => ({
  id: title, title, reason: 'Unused', ownerId: '1', ownerEmail: 'ayse@example.com', status,
  createdAt: '2026-12-24T10:00:00Z', updatedAt: '2026-12-24T10:00:00Z',
  submittedAt: null, cancelledAt: null, assets: [{ id: 'a', name: 'Customers', type: 'Table' }],
})

const pageOf = (items: object[], page = 1, totalCount = items.length) =>
  json({ items, page, pageSize: 20, totalCount })

function open(url = '/', signedInAs?: string) {
  if (signedInAs) sessionStorage.setItem('token', tokenFor(signedInAs))
  return render(
    <MemoryRouter initialEntries={[url]}>
      <SessionProvider><App /></SessionProvider>
    </MemoryRouter>,
  )
}

async function signIn() {
  await userEvent.type(screen.getByLabelText('E-posta'), 'ayşe@example.com')
  await userEvent.type(screen.getByLabelText('Şifre'), 'Passw0rd!')
  await userEvent.click(screen.getByRole('button', { name: 'Giriş yap' }))
}

beforeEach(() => {
  fetchMock.mockReset()
  vi.stubGlobal('fetch', fetchMock)
})

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('visitor signs in and sees the change requests', async () => {
  const token = tokenFor('ayşe@example.com')
  fetchMock
    .mockResolvedValueOnce(json({ accessToken: token, expiresIn: 900 }))
    .mockResolvedValueOnce(pageOf([request('Drop Fax column'), request('Hidden plan', 'Draft')]))
  open()
  expect(screen.queryByRole('table')).toBeNull()

  await signIn()

  expect(await screen.findByText('Drop Fax column')).toBeTruthy()
  expect(screen.getByText('Taslak')).toBeTruthy()
  expect(screen.getByText('ayşe@example.com')).toBeTruthy()
  const [login, list] = fetchMock.mock.calls
  expect(login![0]).toBe('/api/auth/login')
  expect(JSON.parse(login![1]!.body as string)).toEqual({ email: 'ayşe@example.com', password: 'Passw0rd!' })
  expect(list![0]).toBe('/api/change-requests?page=1&pageSize=20')
  expect(new Headers(list![1]!.headers).get('Authorization')).toBe(`Bearer ${token}`)
})

test.each([
  [401, 'E-posta veya şifre hatalı'],
  [429, 'Çok fazla istek'],
  [500, 'Beklenmeyen bir hata'],
])('sign-in that fails with %i explains why', async (status, message) => {
  fetchMock.mockResolvedValueOnce(new Response(null, { status }))
  open()

  await signIn()

  expect((await screen.findByRole('alert')).textContent).toContain(message)
  expect(screen.getByRole('button', { name: 'Giriş yap' })).toHaveProperty('disabled', false)
  expect(sessionStorage.length).toBe(0)
})

test('server that cannot be reached is reported', async () => {
  fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'))
  open()

  await signIn()

  expect((await screen.findByRole('alert')).textContent).toContain('ulaşılamıyor')
})

test('session ends when the server refuses the token', async () => {
  fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }))
  open('/', 'ayse@example.com')

  expect(await screen.findByText(/Oturumun süresi doldu/)).toBeTruthy()
  expect(screen.getByLabelText('Şifre')).toBeTruthy()
  expect(sessionStorage.length).toBe(0)
})

test.each([tokenFor('ayse@example.com', -1), 'broken', 'x.%%%.x'])('unusable stored token is dropped', (token) => {
  sessionStorage.setItem('token', token)
  open()

  expect(screen.getByLabelText('Şifre')).toBeTruthy()
  expect(fetchMock).not.toHaveBeenCalled()
})

test('user signs out', async () => {
  fetchMock.mockResolvedValueOnce(pageOf([]))
  open('/', 'ayse@example.com')

  await userEvent.click(await screen.findByRole('button', { name: 'Çıkış yap' }))

  expect(screen.getByLabelText('Şifre')).toBeTruthy()
  expect(screen.queryByText(/Oturumun süresi doldu/)).toBeNull()
  expect(sessionStorage.length).toBe(0)
})

test('text of other users is never treated as HTML', async () => {
  fetchMock.mockResolvedValueOnce(pageOf([request('<img src=x onerror=alert(1)>')]))
  open('/', 'ayse@example.com')

  expect(await screen.findByText('<img src=x onerror=alert(1)>')).toBeTruthy()
  expect(document.querySelector('img')).toBeNull()
})

test('user goes through the pages', async () => {
  fetchMock
    .mockResolvedValueOnce(pageOf([request('First')], 1, 21))
    .mockResolvedValueOnce(pageOf([request('Last')], 2, 21))
  open('/change-requests', 'ayse@example.com')
  await screen.findByText('First')
  expect(screen.getByRole('button', { name: 'Önceki' })).toHaveProperty('disabled', true)

  await userEvent.click(screen.getByRole('button', { name: 'Sonraki' }))

  expect(await screen.findByText('Last')).toBeTruthy()
  expect(screen.queryByText('First')).toBeNull()
  expect(screen.getByRole('button', { name: 'Sonraki' })).toHaveProperty('disabled', true)
  expect(fetchMock.mock.calls[1]![0]).toBe('/api/change-requests?page=2&pageSize=20')
})

test('empty list is explained', async () => {
  fetchMock.mockResolvedValueOnce(pageOf([]))
  open('/', 'ayse@example.com')

  expect(await screen.findByText(/Henüz değişiklik talebi yok/)).toBeTruthy()
})

test('failed list can be loaded again', async () => {
  fetchMock
    .mockResolvedValueOnce(json({ detail: 'Try later.' }, 503))
    .mockResolvedValueOnce(pageOf([request('Drop Fax column')]))
  open('/', 'ayse@example.com')

  expect((await screen.findByRole('alert')).textContent).toContain('şu anda cevap veremiyor')
  await userEvent.click(screen.getByRole('button', { name: 'Tekrar dene' }))

  expect(await screen.findByText('Drop Fax column')).toBeTruthy()
  await waitFor(() => expect(screen.queryByRole('alert')).toBeNull())
})

test('unknown address shows a way back', () => {
  open('/nothing', 'ayse@example.com')

  expect(screen.getByRole('heading', { name: 'Sayfa bulunamadı' })).toBeTruthy()
  expect(fetchMock).not.toHaveBeenCalled()
})
