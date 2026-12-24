import { useState, type FormEvent } from 'react'
import { ApiError } from '../api'
import { useSession } from '../session'

export function SignInPage() {
  const { expired, signIn } = useSession()
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    setSending(true)
    setError(null)
    try {
      await signIn(String(form.get('email')), String(form.get('password')))
    } catch (reason) {
      setError(reason instanceof ApiError && reason.status === 401
        // The server does not say which one it is, so that nobody can find out who has an account.
        ? 'E-posta veya şifre hatalı ya da hesap geçici olarak kilitli.'
        : (reason as Error).message)
      setSending(false)
    }
  }

  return (
    <main className="sign-in">
      <h1>ChangeGuard</h1>
      <p>Bir değişikliğin neyi etkileyeceğini yayına almadan önce gör.</p>
      {expired && !error && <p className="notice">Oturumun süresi doldu. Yeniden giriş yap.</p>}
      <form onSubmit={submit}>
        <label>
          E-posta
          {/* Not type="email": browsers refuse addresses with letters such as "ş". */}
          <input name="email" inputMode="email" autoCapitalize="none" autoComplete="username" required autoFocus />
        </label>
        <label>
          Şifre
          <input name="password" type="password" autoComplete="current-password" required />
        </label>
        {error && <p role="alert" className="error">{error}</p>}
        <button type="submit" className="primary" disabled={sending}>Giriş yap</button>
      </form>
    </main>
  )
}
