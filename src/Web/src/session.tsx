import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { ApiError, send, type RequestOptions } from './api'

export type User = { token: string; id: string; email: string; roles: string[]; expiresAt: number }

type Session = {
  user: User | null
  /** True after the session ended by itself, so that the sign-in page can explain it. */
  expired: boolean
  signIn: (email: string, password: string) => Promise<void>
  signOut: () => void
  /** Sends a request as the signed-in user. */
  request: <T>(path: string, options?: Omit<RequestOptions, 'token'>) => Promise<T>
}

// Belongs to this tab only and is gone when the tab is closed.
const StorageKey = 'token'

const SessionContext = createContext<Session | null>(null)

/** Only for display. The services check the signature themselves. */
function readToken(token: string | null): User | null {
  try {
    const payload = token!.split('.')[1]!.replaceAll('-', '+').replaceAll('_', '/')
    const bytes = Uint8Array.from(atob(payload), (character) => character.charCodeAt(0))
    const claims = JSON.parse(new TextDecoder().decode(bytes))
    const expiresAt = claims.exp * 1000
    if (!(expiresAt > Date.now())) return null
    // With a single role the claim is text, with several it is a list.
    const roles = [claims.role ?? []].flat()
    return { token: token!, id: claims.sub, email: String(claims.email), roles, expiresAt }
  } catch {
    return null
  }
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState(() => readToken(sessionStorage.getItem(StorageKey)))
  const [expired, setExpired] = useState(false)

  const end = useCallback((byItself: boolean) => {
    sessionStorage.removeItem(StorageKey)
    setUser(null)
    setExpired(byItself)
  }, [])

  useEffect(() => {
    if (!user) return
    const timer = setTimeout(() => end(true), user.expiresAt - Date.now())
    return () => clearTimeout(timer)
  }, [user, end])

  const session = useMemo<Session>(() => ({
    user,
    expired,
    async signIn(email, password) {
      const { accessToken } = await send<{ accessToken: string }>(
        '/api/auth/login', { method: 'POST', body: { email, password } })
      sessionStorage.setItem(StorageKey, accessToken)
      setUser(readToken(accessToken))
      setExpired(false)
    },
    signOut: () => end(false),
    async request(path, options) {
      try {
        return await send(path, { ...options, token: user?.token })
      } catch (error) {
        if (error instanceof ApiError && error.status === 401) end(true)
        throw error
      }
    },
  }), [user, expired, end])

  return <SessionContext value={session}>{children}</SessionContext>
}

export function useSession(): Session {
  const session = useContext(SessionContext)
  if (!session) throw new Error('SessionProvider is missing.')
  return session
}
