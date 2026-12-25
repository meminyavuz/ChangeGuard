import { useId, useState } from 'react'

// The same rules as in the Identity service, which has the last word.
const rules: [string, (password: string) => boolean][] = [
  ['En az 6 karakter', (password) => password.length >= 6],
  ['Bir küçük harf', (password) => /[a-z]/.test(password)],
  ['Bir büyük harf', (password) => /[A-Z]/.test(password)],
  ['Bir rakam', (password) => /[0-9]/.test(password)],
  ['Bir özel karakter (! ? . gibi)', (password) => /[^A-Za-z0-9]/.test(password)],
]

export const followsRules = (password: string) => rules.every(([, isMet]) => isMet(password))

type Props = {
  label: string
  value: string
  onChange: (value: string) => void
  /** A new password shows which rules it already follows. */
  isNew?: boolean
}

export function PasswordField({ label, value, onChange, isNew = false }: Props) {
  const id = useId()
  const [visible, setVisible] = useState(false)

  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <div className="password">
        <input
          id={id}
          type={visible ? 'text' : 'password'}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          autoComplete={isNew ? 'new-password' : 'current-password'}
          autoCapitalize="none"
          spellCheck={false}
          aria-describedby={isNew ? `${id}-rules` : undefined}
          required
        />
        <button type="button" aria-label={visible ? 'Şifreyi gizle' : 'Şifreyi göster'} onClick={() => setVisible(!visible)}>
          {visible ? 'Gizle' : 'Göster'}
        </button>
      </div>
      {isNew && (
        <ul id={`${id}-rules`} className="rules">
          {rules.map(([text, isMet]) => <li key={text} className={isMet(value) ? 'met' : ''}>{text}</li>)}
        </ul>
      )}
    </div>
  )
}
