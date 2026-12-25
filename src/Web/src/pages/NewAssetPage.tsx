import { useState } from 'react'
import { useNavigate } from 'react-router'
import type { Asset } from '../api'
import { AssetForm, type AssetInput } from '../components/AssetForm'
import { ErrorMessage } from '../components/ErrorMessage'
import { assetProblem } from '../labels'
import { useSession } from '../session'

export function NewAssetPage() {
  const { request, user } = useSession()
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function create(input: AssetInput) {
    setBusy(true)
    setError(null)
    try {
      const created = await request<Asset>('/api/assets', { method: 'POST', body: input })
      navigate(`/catalog/${created.id}`, { replace: true })
    } catch (reason) {
      setError(assetProblem(reason))
      setBusy(false)
    }
  }

  return (
    <>
      <h1>Yeni varlık</h1>
      {user!.roles.includes('Admin')
        ? (
          <>
            <p>Neyi kullandığını ve onu kimin kullandığını sonraki sayfada eklersin.</p>
            {error && <ErrorMessage message={error} />}
            <AssetForm saveLabel="Kataloğa ekle" busy={busy} onSave={create} onCancel={() => navigate('/catalog')} />
          </>
        )
        : <p>Kataloğa varlık eklemek için Yönetici rolü gerekir.</p>}
    </>
  )
}
