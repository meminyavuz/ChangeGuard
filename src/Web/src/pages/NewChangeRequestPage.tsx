import { useState } from 'react'
import { useNavigate } from 'react-router'
import type { ChangeRequest } from '../api'
import { ChangeRequestForm, type ChangeRequestInput } from '../components/ChangeRequestForm'
import { ErrorMessage } from '../components/ErrorMessage'
import { useSession } from '../session'

export function NewChangeRequestPage() {
  const { request } = useSession()
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function create(input: ChangeRequestInput) {
    setBusy(true)
    setError(null)
    try {
      const created = await request<ChangeRequest>('/api/change-requests', { method: 'POST', body: input })
      navigate(`/change-requests/${created.id}`, { replace: true })
    } catch (reason) {
      setError((reason as Error).message)
      setBusy(false)
    }
  }

  return (
    <>
      <h1>Yeni değişiklik talebi</h1>
      <p>Önce taslak oluşur ve onu yalnızca sen görürsün. Değişecek varlıkları sonraki sayfada eklersin.</p>
      {error && <ErrorMessage message={error} />}
      <ChangeRequestForm saveLabel="Taslağı oluştur" busy={busy} onSave={create} onCancel={() => navigate('/change-requests')} />
    </>
  )
}
