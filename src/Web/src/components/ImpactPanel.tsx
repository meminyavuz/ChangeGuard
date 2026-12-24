import type { Impact } from '../api'
import { assetTypeName, riskNames } from '../labels'

export function ImpactPanel({ impact, title }: { impact: Impact; title: string }) {
  const levels = [...new Set(impact.affectedAssets.map((asset) => asset.level))].sort((a, b) => a - b)

  return (
    <section className="panel">
      <h2>{title} <span className={`badge risk-${impact.risk.toLowerCase()}`}>{riskNames[impact.risk]}</span></h2>
      {impact.missingAssets.map((asset) => (
        <p key={asset.id} className="error">{asset.name} artık katalogda yok, onu kimin kullandığı bilinmiyor.</p>
      ))}
      {impact.affectedAssetCount === 0
        ? <p>Katalogda etkilenen varlık yok. Kataloğa yazılmamış bağlantılar burada görünmez.</p>
        : <p>{impact.affectedAssetCount} varlık ve {impact.affectedTeamCount} ekip etkilenir.</p>}
      <ol className="chain">
        {levels.map((level) => {
          const name = level === 1 ? 'Doğrudan kullananlar' : `${level}. adımda etkilenenler`
          return (
            <li key={level}>
              <h3>{name}</h3>
              <ul aria-label={name}>
                {impact.affectedAssets.filter((asset) => asset.level === level).map((asset) => (
                  <li key={asset.id}>
                    <strong>{asset.name}</strong>
                    <span className="muted">{assetTypeName(asset.type)}, {asset.ownerTeam}</span>
                  </li>
                ))}
              </ul>
            </li>
          )
        })}
      </ol>
    </section>
  )
}
