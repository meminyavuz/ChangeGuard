import { useState } from 'react'
import { Link } from 'react-router'
import type { Asset } from '../api'
import { assetTypeName } from '../labels'
import { AssetIcon } from './Icon'

// The rows in style.css have the same height and distance.
const RowHeight = 58
const Gap = 14
const LineWidth = 56
const Shown = 8

type Props = {
  asset: Asset
  uses: Asset[]
  usedBy: Asset[]
  busy: boolean
  /** Only when the user can change the connections. */
  onRemove?: (user: Asset, used: Asset) => void
}

/** The asset in the middle, what it uses on the left and who uses it on the right. Every box leads to its page. */
export function Neighbors({ asset, uses, usedBy, busy, onRemove }: Props) {
  return (
    <div className="neighbors">
      <Side title="Kullandıkları" none="Hiçbir şeyi kullanmıyor" assets={uses} busy={busy}
        onRemove={onRemove && ((used) => onRemove(asset, used))} />
      <div className="node changed center">
        <strong>{asset.name}</strong>
        <small>{assetTypeName(asset.type)}, {asset.ownerTeam}</small>
      </div>
      <Side title="Kullananlar" none="Kimse kullanmıyor" assets={usedBy} busy={busy} right
        onRemove={onRemove && ((user) => onRemove(user, asset))} />
    </div>
  )
}

type SideProps = {
  title: string
  none: string
  assets: Asset[]
  busy: boolean
  right?: boolean
  onRemove?: (asset: Asset) => void
}

function Side({ title, none, assets, busy, right = false, onRemove }: SideProps) {
  const [all, setAll] = useState(false)
  // One more is not worth a button that needs the same place.
  const shown = all || assets.length <= Shown + 1 ? assets : assets.slice(0, Shown)
  const hidden = assets.length - shown.length
  const rows = shown.length + (hidden > 0 ? 1 : 0)

  return (
    <section className={right ? 'side-list right' : 'side-list'} aria-label={title}>
      <h3>{title} <span>{assets.length}</span></h3>
      <div>
        {assets.length === 0 ? <p className="calm">{none}</p> : (
          <ul>
            {shown.map((item) => (
              <li key={item.id}>
                <Link to={`/catalog/${item.id}`} className="node" title={item.name}>
                  <AssetIcon type={item.type} />
                  <span><strong>{item.name}</strong><small>{assetTypeName(item.type)}, {item.ownerTeam}</small></span>
                </Link>
                {onRemove && (
                  <button type="button" className="plain" disabled={busy} title="Bağlantıyı kaldır"
                    aria-label={`Bağlantıyı kaldır: ${item.name}`} onClick={() => onRemove(item)}>×</button>
                )}
              </li>
            ))}
            {hidden > 0 && <li><button type="button" className="node more" onClick={() => setAll(true)}>{hidden} varlık daha</button></li>}
          </ul>
        )}
        {rows > 0 && <Lines rows={rows} toRight={!right} />}
      </div>
    </section>
  )
}

function Lines({ rows, toRight }: { rows: number; toRight: boolean }) {
  const height = rows * (RowHeight + Gap) - Gap
  const [list, center] = toRight ? [0, LineWidth] : [LineWidth, 0]
  const bend = LineWidth / 2
  return (
    <svg width={LineWidth} height={height} aria-hidden="true">
      {Array.from({ length: rows }, (_, row) => {
        const y = row * (RowHeight + Gap) + RowHeight / 2
        return <path key={row} d={`M${list} ${y}C${bend} ${y} ${bend} ${height / 2} ${center} ${height / 2}`} />
      })}
    </svg>
  )
}
