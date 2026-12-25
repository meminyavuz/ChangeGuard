import { useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router'
import { ApiError, send } from '../api'
import { AccountLayout } from '../components/AccountLayout'
import { EmailField } from '../components/EmailField'
import { followsRules, PasswordField } from '../components/PasswordField'
import { useSession } from '../session'

const weakPassword = 'Şifre kurallara uymuyor. Yukarıdaki listede eksik olanı görebilirsin.'

type Props = {
  title: string
  intro: string
  passwordLabel: string
  saveLabel: string
  codeLifetime: string
  sendPath: string
  savePath: string
}

export function RegisterPage() {
  return (
    <EmailCodePage
      title="Hesap oluştur"
      intro="E-postanı yaz, adresin sana ait olduğunu doğrulamak için bir kod gönderelim."
      passwordLabel="Şifre"
      saveLabel="Hesabı oluştur"
      codeLifetime="24 saat"
      sendPath="/api/auth/register"
      savePath="/api/auth/confirm"
    />
  )
}

export function ForgotPasswordPage() {
  return (
    <EmailCodePage
      title="Şifreni yenile"
      intro="E-postanı yaz, yeni şifre belirlemen için bir kod gönderelim."
      passwordLabel="Yeni şifre"
      saveLabel="Şifreyi değiştir"
      codeLifetime="1 saat"
      sendPath="/api/auth/forgot-password"
      savePath="/api/auth/reset-password"
    />
  )
}

/** First sends a code to an address, then sets a password with it. */
function EmailCodePage({ title, intro, passwordLabel, saveLabel, codeLifetime, sendPath, savePath }: Props) {
  const { signIn } = useSession()
  const navigate = useNavigate()
  const { state } = useLocation()
  const [step, setStep] = useState<'email' | 'code'>('email')
  const [email, setEmail] = useState<string>(state?.email ?? '')
  // Empty when the user came with a code, because then the address is not known.
  const [sentTo, setSentTo] = useState('')
  const [sentAgain, setSentAgain] = useState(false)
  const [code, setCode] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)

  function show(next: 'email' | 'code') {
    setStep(next)
    setSentTo('')
    setSentAgain(false)
    setError(null)
  }

  async function run(action: () => Promise<void>, explain: (error: ApiError) => string) {
    setSending(true)
    setError(null)
    try {
      await action()
    } catch (reason) {
      setError(reason instanceof ApiError && reason.status === 400 ? explain(reason) : (reason as Error).message)
    }
    setSending(false)
  }

  const sendCode = (address: string) => run(async () => {
    await send(sendPath, { method: 'POST', body: { email: address } })
    setSentAgain(sentTo === address)
    setSentTo(address)
    setStep('code')
  }, () => 'E-posta adresi geçerli değil.')

  function save(event: FormEvent) {
    event.preventDefault()
    if (!followsRules(password)) {
      setError(weakPassword)
      return
    }
    void run(async () => {
      await send(savePath, { method: 'POST', body: { code: code.trim(), password } })
      try {
        if (sentTo) {
          await signIn(sentTo, password)
          return
        }
      } catch {
        // The password is saved. The user can still sign in on the usual page.
      }
      await navigate('/', { state: { email: sentTo, passwordReady: true } })
    }, ({ fields }) => fields.some((field) => field.startsWith('Password'))
      ? weakPassword
      : 'Kod hatalı, süresi dolmuş veya daha önce kullanılmış. Yeni bir kod isteyebilirsin.')
  }

  return (
    <AccountLayout title={title}>
      {step === 'email' ? (
        <>
          <p>{intro}</p>
          <form key="email" onSubmit={(event) => { event.preventDefault(); void sendCode(email.trim()) }}>
            <EmailField value={email} onChange={setEmail} />
            {error && <p role="alert" className="error">{error}</p>}
            <button type="submit" className="primary" disabled={sending}>
              {sending ? 'Gönderiliyor…' : 'Kod gönder'}
            </button>
          </form>
        </>
      ) : (
        <>
          {sentTo ? (
            <div className="notice">
              {/* The same text for every address: it must not show who has an account. */}
              <p role="status">
                <strong>{sentTo}</strong> adresine bir e-posta {sentAgain ? 'daha istendi' : 'gönderdik'}.{' '}
                {sentAgain
                  ? 'Saatte en fazla 5 e-posta gönderilir.'
                  : `İçindeki kod ${codeLifetime} geçerli. Kod yoksa nedeni e-postada yazar. Gelmediyse istenmeyen postalara da bak.`}
              </p>
              <p className="actions">
                <button type="button" className="link" disabled={sending} onClick={() => void sendCode(sentTo)}>Yeniden gönder</button>
                <button type="button" className="link" onClick={() => show('email')}>Adresi değiştir</button>
              </p>
            </div>
          ) : (
            <p>Sana gelen e-postadaki kodu ve şifreni yaz. Kod {codeLifetime} geçerlidir.</p>
          )}
          <form key="code" onSubmit={save}>
            <label>
              E-postadaki kod
              <input
                className="code"
                value={code}
                onChange={(event) => setCode(event.target.value)}
                autoComplete="one-time-code"
                autoCapitalize="none"
                spellCheck={false}
                required
                autoFocus
              />
            </label>
            <PasswordField label={passwordLabel} value={password} onChange={setPassword} isNew />
            {error && <p role="alert" className="error">{error}</p>}
            <button type="submit" className="primary" disabled={sending}>
              {sending ? 'Kaydediliyor…' : saveLabel}
            </button>
          </form>
        </>
      )}
      <p className="links">
        <Link to="/" state={{ email }}>← Giriş yap</Link>
        {step === 'email'
          ? <button type="button" className="link" onClick={() => show('code')}>Kodum zaten var</button>
          : !sentTo && <button type="button" className="link" onClick={() => show('email')}>Yeni kod iste</button>}
      </p>
    </AccountLayout>
  )
}
