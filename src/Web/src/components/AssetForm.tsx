import type { FormEvent } from 'react'
import type { Asset, Team } from '../api'
import { useLoad } from '../hooks'
import { assetTypes } from '../labels'

export type AssetInput = Pick<Asset, 'name' | 'type' | 'ownerTeam'>

type Props = {
  initial?: AssetInput
  saveLabel: string
  busy: boolean
  onSave: (input: AssetInput) => void
  onCancel: () => void
}

export function AssetForm({ initial, saveLabel, busy, onSave, onCancel }: Props) {
  // Only suggestions, so that the same team is not written in two ways. The form also works without them.
  const teams = useLoad<Team[]>('/api/assets/teams')

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const text = (name: string) => String(form.get(name)).trim()
    onSave({ name: text('name'), type: text('type'), ownerTeam: text('ownerTeam') })
  }

  return (
    <form className="panel" onSubmit={submit}>
      <label>
        Ad
        <input name="name" defaultValue={initial?.name} maxLength={200} pattern=".*\S.*" required autoFocus />
      </label>
      <label>
        Tür
        <select name="type" defaultValue={initial?.type ?? ''} required>
          <option value="" disabled>Seç</option>
          {assetTypes.map(([type, name]) => <option key={type} value={type}>{name}</option>)}
        </select>
      </label>
      <label>
        Sorumlu ekip
        <input name="ownerTeam" defaultValue={initial?.ownerTeam} maxLength={100} pattern=".*\S.*" required list="teams" autoComplete="off" />
      </label>
      <datalist id="teams">{teams.data?.map((team) => <option key={team.name} value={team.name} />)}</datalist>
      <div className="actions">
        <button type="submit" className="primary" disabled={busy}>{saveLabel}</button>
        <button type="button" onClick={onCancel}>Vazgeç</button>
      </div>
    </form>
  )
}
