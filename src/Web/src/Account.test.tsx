import { cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test } from 'vitest'
import { json, open, serve, tokenFor } from './testing'

const empty = (status: number) => new Response(null, { status })
const accepted = () => json({ message: 'Check your email to continue.' }, 202)
const signedIn = () => json({ accessToken: tokenFor('ayse@example.com') })
const emptyList = () => json({ items: [], page: 1, pageSize: 20, totalCount: 0 })

const click = (name: string) => userEvent.click(screen.getByRole('button', { name }))
const type = (label: string, text: string) => userEvent.type(screen.getByLabelText(label), text)

/** Asks for a code, then fills in the code from the email and the password. */
async function finish(sendName: string, passwordLabel: string, saveName: string, password = 'Passw0rd!') {
  await type('E-posta', ' ayse@example.com ')
  await click(sendName)
  await userEvent.type(await screen.findByLabelText('E-postadaki kod'), ' abc-123 ')
  await type(passwordLabel, password)
  await click(saveName)
}

const register = (password?: string) => finish('Kod gönder', 'Şifre', 'Hesabı oluştur', password)

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

test('visitor registers and is signed in', async () => {
  const changes = serve({
    'POST /api/auth/register': accepted,
    'POST /api/auth/confirm': () => json({ id: '1' }, 201),
    'POST /api/auth/login': signedIn,
    'GET /api/change-requests?page=1&pageSize=20': emptyList,
  })
  open('/')
  await userEvent.click(screen.getByRole('link', { name: 'Hesap oluştur' }))

  await register()

  expect(await screen.findByText(/Henüz değişiklik talebi yok/)).toBeTruthy()
  expect(changes).toEqual([
    { call: 'POST /api/auth/register', body: { email: 'ayse@example.com' } },
    { call: 'POST /api/auth/confirm', body: { code: 'abc-123', password: 'Passw0rd!' } },
    { call: 'POST /api/auth/login', body: { email: 'ayse@example.com', password: 'Passw0rd!' } },
  ])
})

test('forgotten password is replaced, starting with the email that was already typed', async () => {
  const changes = serve({
    'POST /api/auth/forgot-password': accepted,
    'POST /api/auth/reset-password': () => empty(204),
    'POST /api/auth/login': signedIn,
    'GET /api/change-requests?page=1&pageSize=20': emptyList,
  })
  open('/')
  await type('E-posta', 'ayse@example.com')
  await userEvent.click(screen.getByRole('link', { name: 'Şifremi unuttum' }))
  expect(screen.getByLabelText('E-posta')).toHaveProperty('value', 'ayse@example.com')

  await click('Kod gönder')
  await userEvent.type(await screen.findByLabelText('E-postadaki kod'), 'abc-123')
  await type('Yeni şifre', 'Passw0rd!')
  await click('Şifreyi değiştir')

  expect(await screen.findByText(/Henüz değişiklik talebi yok/)).toBeTruthy()
  expect(changes.map((change) => change.call)).toEqual([
    'POST /api/auth/forgot-password', 'POST /api/auth/reset-password', 'POST /api/auth/login'])
})

test('code can be used without asking for a new one', async () => {
  const changes = serve({ 'POST /api/auth/reset-password': () => empty(204) })
  open('/forgot-password')

  await click('Kodum zaten var')
  await type('E-postadaki kod', 'abc-123')
  await type('Yeni şifre', 'Passw0rd!')
  await click('Şifreyi değiştir')

  // The address is not known here, so the user signs in with it.
  expect(await screen.findByText('Şifren hazır. Şimdi giriş yapabilirsin.')).toBeTruthy()
  expect(changes).toHaveLength(1)
})

test('sign-in page opens when the code belonged to another account', async () => {
  serve({
    'POST /api/auth/register': accepted,
    'POST /api/auth/confirm': () => json({ id: '1' }, 201),
    'POST /api/auth/login': () => empty(401),
  })
  open('/register')

  await register()

  expect(await screen.findByText('Şifren hazır. Şimdi giriş yapabilirsin.')).toBeTruthy()
})

test('weak password is explained before anything is sent', async () => {
  const changes = serve({ 'POST /api/auth/register': accepted })
  open('/register')

  await register('password')

  expect(screen.getByRole('alert').textContent).toContain('Şifre kurallara uymuyor')
  expect(screen.getByText('Bir küçük harf').className).toBe('met')
  expect(screen.getByText('Bir büyük harf').className).toBe('')
  expect(screen.getByText('Bir rakam').className).toBe('')
  expect(changes).toHaveLength(1)
})

test.each([
  ['Kod hatalı', { detail: 'The code is wrong, expired or already used.' }],
  ['Şifre kurallara uymuyor', { errors: { PasswordTooShort: ['Too short.'] } }],
])('refused answer is explained: %s', async (message, problem) => {
  serve({ 'POST /api/auth/register': accepted, 'POST /api/auth/confirm': () => json(problem, 400) })
  open('/register')

  await register()

  expect((await screen.findByRole('alert')).textContent).toContain(message)
  expect(screen.getByLabelText('E-postadaki kod')).toHaveProperty('value', ' abc-123 ')
})

test.each([
  [400, 'E-posta adresi geçerli değil'],
  [503, 'şu anda cevap veremiyor'],
])('code that was not sent (%i) keeps the first step open', async (status, message) => {
  serve({ 'POST /api/auth/register': () => empty(status) })
  open('/register')

  await type('E-posta', 'ayse')
  await click('Kod gönder')

  expect((await screen.findByRole('alert')).textContent).toContain(message)
  expect(screen.queryByLabelText('E-postadaki kod')).toBeNull()
})

test('code can be sent again or to another address', async () => {
  const changes = serve({ 'POST /api/auth/register': accepted })
  open('/register')
  await type('E-posta', 'ayse@example.com')
  await click('Kod gönder')

  await userEvent.click(await screen.findByRole('button', { name: 'Yeniden gönder' }))
  await waitFor(() => expect(changes).toHaveLength(2))
  expect(await screen.findByText(/Saatte en fazla 5 e-posta/)).toBeTruthy()

  await click('Adresi değiştir')
  expect(screen.getByLabelText('E-posta')).toHaveProperty('value', 'ayse@example.com')
})

test('password can be made visible', async () => {
  open('/')
  expect(screen.getByLabelText('Şifre')).toHaveProperty('type', 'password')

  await click('Şifreyi göster')
  expect(screen.getByLabelText('Şifre')).toHaveProperty('type', 'text')

  await click('Şifreyi gizle')
  expect(screen.getByLabelText('Şifre')).toHaveProperty('type', 'password')
})

test('signed-in user does not see the registration', async () => {
  serve({ 'GET /api/change-requests?page=1&pageSize=20': emptyList })
  open('/register', tokenFor('ayse@example.com'))

  expect(await screen.findByText(/Henüz değişiklik talebi yok/)).toBeTruthy()
})
