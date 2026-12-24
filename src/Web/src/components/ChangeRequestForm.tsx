import type { FormEvent } from 'react'

export type ChangeRequestInput = { title: string; reason: string }

type Props = {
  initial?: ChangeRequestInput
  saveLabel: string
  busy: boolean
  onSave: (input: ChangeRequestInput) => void
  onCancel: () => void
}

export function ChangeRequestForm({ initial, saveLabel, busy, onSave, onCancel }: Props) {
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    onSave({ title: String(form.get('title')), reason: String(form.get('reason')) })
  }

  return (
    <form className="panel" onSubmit={submit}>
      <label>
        Başlık
        <input name="title" defaultValue={initial?.title} maxLength={200} required autoFocus />
      </label>
      <label>
        Gerekçe
        <textarea name="reason" defaultValue={initial?.reason} maxLength={2000} rows={5} required />
      </label>
      <div className="actions">
        <button type="submit" className="primary" disabled={busy}>{saveLabel}</button>
        <button type="button" onClick={onCancel}>Vazgeç</button>
      </div>
    </form>
  )
}
