import { useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import type { Asset, ChangeRequest } from '../api'
import { ChangeRequestForm, type ChangeRequestInput } from '../components/ChangeRequestForm'
import { ErrorMessage } from '../components/ErrorMessage'
import { useLoad } from '../hooks'
import { assetTypeName } from '../labels'
import { useSession } from '../session'

export function NewChangeRequestPage() {
  const { request } = useSession()
  const navigate = useNavigate()
  // Set when the user looked at the impact of an asset first.
  const assetId = useSearchParams()[0].get('asset')
  const asset = useLoad<Asset>(assetId && `/api/assets/${encodeURIComponent(assetId)}`)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function create(input: ChangeRequestInput) {
    setBusy(true)
    setError(null)
    try {
      const created = await request<ChangeRequest>('/api/change-requests', { method: 'POST', body: input })
      const url = `/change-requests/${created.id}`
      let state
      if (assetId) {
        try {
          await request(`/api${url}/assets/${encodeURIComponent(assetId)}`, { method: 'PUT' })
        } catch (reason) {
          // The draft exists, so the user continues there and can add the asset again.
          state = { assetNotAdded: (reason as Error).message }
        }
      }
      navigate(url, { replace: true, state })
    } catch (reason) {
      setError((reason as Error).message)
      setBusy(false)
    }
  }

  return (
    <>
      <h1>Yeni değişiklik talebi</h1>
      <p>Önce taslak oluşur ve onu yalnızca sen görürsün. {!assetId && 'Değişecek varlıkları sonraki sayfada eklersin.'}</p>
      {asset.data && (
        <p className="notice">Değişecek varlık: <strong>{asset.data.name}</strong> ({assetTypeName(asset.data.type)}, {asset.data.ownerTeam})</p>
      )}
      {asset.error && <ErrorMessage message={`Seçtiğin varlık açılamadı. ${asset.error.message}`} />}
      {error && <ErrorMessage message={error} />}
      <ChangeRequestForm saveLabel="Taslağı oluştur" busy={busy} onSave={create} onCancel={() => navigate('/change-requests')} />
    </>
  )
}
