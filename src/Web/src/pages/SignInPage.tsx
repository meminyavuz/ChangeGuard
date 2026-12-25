import { useState, type FormEvent } from 'react'
import { Link, useLocation } from 'react-router'
import { ApiError } from '../api'
import { AccountLayout } from '../components/AccountLayout'
import { EmailField } from '../components/EmailField'
import { PasswordField } from '../components/PasswordField'
import { useSession } from '../session'

export function SignInPage() {
  const { expired, signIn } = useSession()
  const { state } = useLocation()
  const [email, setEmail] = useState<string>(state?.email ?? '')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setSending(true)
    setError(null)
    try {
      await signIn(email.trim(), password)
    } catch (reason) {
      setError(reason instanceof ApiError && reason.status === 401
        // The server does not say which one it is, so that nobody can find out who has an account.
        ? 'E-posta veya şifre hatalı ya da hesap geçici olarak kilitli.'
        : (reason as Error).message)
      setSending(false)
    }
  }

  return (
    <AccountLayout title="Giriş yap">
      {expired && !error && <p className="notice">Oturumun süresi doldu. Yeniden giriş yap.</p>}
      {state?.passwordReady && !error && <p role="status" className="notice">Şifren hazır. Şimdi giriş yapabilirsin.</p>}
      <form onSubmit={submit}>
        <EmailField value={email} onChange={setEmail} />
        <PasswordField label="Şifre" value={password} onChange={setPassword} />
        {error && <p role="alert" className="error">{error}</p>}
        <button type="submit" className="primary" disabled={sending}>
          {sending ? 'Giriş yapılıyor…' : 'Giriş yap'}
        </button>
      </form>
      <p className="links">
        <Link to="/forgot-password" state={{ email }}>Şifremi unuttum</Link>
        <span>Hesabın yok mu? <Link to="/register" state={{ email }}>Hesap oluştur</Link></span>
      </p>
    </AccountLayout>
  )
}
