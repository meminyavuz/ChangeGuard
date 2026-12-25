import { useState } from 'react'
import { Link } from 'react-router'
import type { ChangedAsset, Impact } from '../api'
import { assetTypeName, riskNames } from '../labels'
import { ColumnReasons } from './ColumnReasons'
import { ImpactMap, MapLimit } from './ImpactMap'
import { RiskScore } from './RiskScore'

type Props = { impact: Impact; changed: ChangedAsset[]; title: string }

export function ImpactPanel({ impact, changed, title }: Props) {
  // On a phone the list is easier to read than a map that has to be moved.
  const [asMap, setAsMap] = useState(() => window.matchMedia?.('(min-width: 60rem)').matches ?? false)
  const { affectedAssets, affectedAssetCount } = impact
  // Approvals from before the map existed do not say who uses what.
  const canBeMap = affectedAssetCount > 0 && affectedAssetCount <= MapLimit && affectedAssets.every((asset) => asset.uses)

  return (
    <section className="panel">
      <div className="title">
        <h2>{title} <span className={`badge risk-${impact.risk.toLowerCase()}`}>{riskNames[impact.risk]}</span></h2>
        {canBeMap && (
          <div className="choice" role="group" aria-label="Görünüm">
            <button type="button" aria-pressed={asMap} onClick={() => setAsMap(true)}>Harita</button>
            <button type="button" aria-pressed={!asMap} onClick={() => setAsMap(false)}>Liste</button>
          </div>
        )}
      </div>
      {impact.missingAssets.map((asset) => (
        <p key={asset.id} className="error">{asset.name} artık katalogda yok, onu kimin kullandığı bilinmiyor.</p>
      ))}
      {impact.missingColumns?.map((column) => (
        <p key={`${column.assetId} ${column.name}`} className="error">
          {column.assetName} tablosunun {column.name} kolonu artık katalogda yok, onu kimin kullandığı bilinmiyor.
        </p>
      ))}
      {affectedAssetCount === 0
        ? <p>Katalogda etkilenen varlık yok. Kataloğa yazılmamış bağlantılar burada görünmez.</p>
        : <p>{affectedAssetCount} varlık ve {impact.affectedTeamCount} ekip etkilenir.</p>}
      <RiskScore impact={impact} />
      {affectedAssetCount > 0 && (canBeMap && asMap
        ? <ImpactMap changed={changed} affected={affectedAssets} />
        : <ImpactList affected={affectedAssets} changed={changed} />)}
    </section>
  )
}

function ImpactList({ affected, changed }: { affected: Impact['affectedAssets']; changed: ChangedAsset[] }) {
  const levels = [...new Set(affected.map((asset) => asset.level))].sort((a, b) => a - b)

  return (
    <ol className="chain">
      {levels.map((level) => {
        const name = level === 1 ? 'Doğrudan etkilenenler' : `${level}. adımda etkilenenler`
        return (
          <li key={level}>
            <h3>{name}</h3>
            <ul aria-label={name}>
              {affected.filter((asset) => asset.level === level).map((asset) => (
                <li key={asset.id}>
                  <Link to={`/catalog/${asset.id}`}>{asset.name}</Link>
                  <span className="muted">{assetTypeName(asset.type)}, {asset.ownerTeam}</span>
                  <ColumnReasons usages={asset.columnUsages} changed={changed} />
                </li>
              ))}
            </ul>
          </li>
        )
      })}
    </ol>
  )
}
