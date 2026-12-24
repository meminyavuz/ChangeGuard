import { render } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { vi } from 'vitest'
import { App } from './App'
import { SessionProvider } from './session'

const encode = (value: object) =>
  btoa(String.fromCharCode(...new TextEncoder().encode(JSON.stringify(value))))
    .replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '')

export function tokenFor(email: string, { secondsLeft = 900, id = '1', roles = 'User' as string | string[] } = {}) {
  return `x.${encode({ sub: id, email, role: roles, exp: Math.floor(Date.now() / 1000) + secondsLeft })}.x`
}

export const json = (body: unknown, status = 200) => Response.json(body, { status })

export function open(url: string, token?: string) {
  if (token) sessionStorage.setItem('token', token)
  return render(
    <MemoryRouter initialEntries={[url]}>
      <SessionProvider><App /></SessionProvider>
    </MemoryRouter>,
  )
}

/** Answers by method and path. What is not listed gets 404. Returns the requests that changed something. */
export function serve(answers: Record<string, (body: any) => Response | Promise<Response>>) {
  const changes: { call: string; body: any }[] = []
  vi.stubGlobal('fetch', vi.fn(async (path: string, { method, body }: RequestInit) => {
    const call = `${method} ${path}`
    const parsed = body ? JSON.parse(body as string) : undefined
    if (method !== 'GET') changes.push({ call, body: parsed })
    return answers[call]?.(parsed) ?? new Response(null, { status: 404 })
  }))
  return changes
}
