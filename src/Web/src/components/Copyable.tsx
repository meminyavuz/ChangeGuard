import { useState } from 'react'

export function Copyable({ name, value }: { name: string; value: string }) {
  const [state, setState] = useState<'idle' | 'copied' | 'failed'>('idle')

  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setState('copied')
    } catch {
      setState('failed')
    }
  }

  return (
    <div className="copyable">
      <small>{name}</small>
      <code>{value}</code>
      <button type="button" aria-label={`Kopyala: ${name}`} onClick={copy}>{state === 'copied' ? 'Kopyalandı' : 'Kopyala'}</button>
      {state === 'failed' && <small role="status">Kopyalanamadı, elle seçip kopyala.</small>}
    </div>
  )
}
