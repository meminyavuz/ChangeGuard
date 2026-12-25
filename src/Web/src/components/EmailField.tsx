type Props = { value: string; onChange: (value: string) => void }

export function EmailField({ value, onChange }: Props) {
  return (
    <label>
      E-posta
      {/* Not type="email": browsers refuse addresses with letters such as "ş". */}
      <input
        value={value}
        onChange={(event) => onChange(event.target.value)}
        name="email"
        inputMode="email"
        autoCapitalize="none"
        autoComplete="username"
        spellCheck={false}
        required
        autoFocus={!value}
      />
    </label>
  )
}
