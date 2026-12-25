import { useState } from 'react'
import { Link } from 'react-router'
import type { AssetReference, ChangedAsset, Impact } from '../api'
import { assetTypeName } from '../labels'
import { ColumnReasons } from './ColumnReasons'

type AffectedAsset = Impact['affectedAssets'][number]
type Node = AssetReference & { level: number; ownerTeam?: string; detail: string; unsure: boolean; x: number; y: number; from: string[] }

const Width = 184
const Height = 58
const GapX = 60
const GapY = 14

/** More boxes than this cannot be read. The list shows them all. */
export const MapLimit = 60

/** Places the changed assets on the left and every further step one column to the right. */
function layOut(changed: ChangedAsset[], affected: AffectedAsset[]): Node[] {
  const nodes = new Map<string, Node>()
  let above = new Map<string, number>()
  const columns: { asset: ChangedAsset & Partial<AffectedAsset>; from: string[] }[][] =
    [changed.map((asset) => ({ asset, from: [] }))]

  for (const asset of affected) {
    (columns[asset.level] ??= []).push({ asset, from: asset.uses ?? [] })
  }

  const rows = Math.max(...columns.map((column) => column.length))
  columns.forEach((column, level) => {
    // Only the lines from the step before are drawn: they are the shortest way from the change to the asset.
    // Without one, a table of which only a few columns change was affected as a whole by something else.
    const placed = column.map(({ asset, from }) => {
      const near = from.filter((id) => above.has(id))
      return { asset, from: near.length > 0 ? near : from.filter((id) => nodes.has(id)) }
    })
    // Close to what they use, so that fewer lines cross.
    const middle = ({ from }: { from: string[] }) =>
      from.reduce((sum, id) => sum + (above.get(id) ?? 0), 0) / Math.max(1, from.length)
    placed.sort((a, b) => middle(a) - middle(b))
    above = new Map(placed.map(({ asset }, row) => [asset.id, row]))
    const top = ((rows - placed.length) * (Height + GapY)) / 2
    placed.forEach(({ asset, from }, row) => nodes.set(asset.id, {
      id: asset.id, name: asset.name, type: asset.type, ownerTeam: asset.ownerTeam, level, from,
      detail: asset.columnChanges?.length
        ? asset.columnChanges.map((change) => change.name).join(', ')
        : [assetTypeName(asset.type), asset.ownerTeam].filter(Boolean).join(', '),
      // It may not be affected at all, because nobody knows whether it uses the changed columns.
      unsure: Boolean(asset.columnUsages?.length && asset.uses?.length === asset.columnUsages.length
        && asset.columnUsages.every((usage) => usage.columns.length === 0)),
      x: level * (Width + GapX), y: top + row * (Height + GapY),
    }))
  })
  return [...nodes.values()]
}

/** Everything between the change and an asset, the asset included. */
function wayTo(id: string, nodes: Map<string, Node>): Set<string> {
  const way = new Set([id])
  for (const step of way) nodes.get(step)?.from.forEach((source) => way.add(source))
  return way
}

export function ImpactMap({ changed, affected }: { changed: ChangedAsset[]; affected: AffectedAsset[] }) {
  const [selected, setSelected] = useState<string | null>(null)
  const [pointed, setPointed] = useState<string | null>(null)
  const [team, setTeam] = useState<string | null>(null)

  const nodes = layOut(changed, affected)
  const byId = new Map(nodes.map((node) => [node.id, node]))
  const teams = [...new Set(affected.map((asset) => asset.ownerTeam))].sort((a, b) => a.localeCompare(b, 'tr'))
  const active = byId.get(pointed ?? selected ?? '')
  const way = active && wayTo(active.id, byId)
  // The columns explain the first step of the way.
  const first = active && affected.filter((asset) => way!.has(asset.id)).find((asset) => asset.columnUsages?.length)

  const names: string[] = []
  for (let step = active; step; step = byId.get(step.from[0] ?? '')) names.unshift(step.name)

  const width = Math.max(...nodes.map((node) => node.x)) + Width
  const height = Math.max(...nodes.map((node) => node.y)) + Height
  const dimmed = (node: Node) => way ? !way.has(node.id) : team !== null && node.level > 0 && node.ownerTeam !== team

  return (
    <div className="map">
      {teams.length > 1 && (
        <div className="chips" role="group" aria-label="Ekibe göre vurgula">
          {teams.map((name) => (
            <button key={name} type="button" aria-pressed={team === name} onClick={() => setTeam(team === name ? null : name)}>
              {name} <span className="muted">{affected.filter((asset) => asset.ownerTeam === name).length}</span>
            </button>
          ))}
        </div>
      )}
      <div className="canvas" tabIndex={0} role="group" aria-label="Etki haritası">
        <div style={{ width, height }}>
          <svg width={width} height={height} aria-hidden="true">
            {nodes.flatMap((node) => node.from.map((id) => {
              const source = byId.get(id)!
              const [startX, startY, endX, endY] = [source.x + Width, source.y + Height / 2, node.x, node.y + Height / 2]
              const bend = GapX / 2
              return (
                <path key={`${id} ${node.id}`} className={way?.has(node.id) && way.has(id) ? 'lit' : way ? 'dim' : ''}
                  d={`M${startX} ${startY}C${startX + bend} ${startY} ${endX - bend} ${endY} ${endX} ${endY}`} />
              )
            }))}
          </svg>
          {nodes.map((node) => {
            const content = (
              <>
                <strong>{node.name}</strong>
                <small>{node.detail}</small>
              </>
            )
            const place = { left: node.x, top: node.y, width: Width, height: Height }
            const look = `node${node.level === 0 ? ' changed' : ''}${node.unsure ? ' unsure' : ''}${dimmed(node) ? ' dim' : ''}`
            return node.level === 0
              ? <div key={node.id} className={look} style={place} title={node.name}>{content}</div>
              : (
                <button key={node.id} type="button" className={look} style={place} title={node.name}
                  aria-pressed={selected === node.id}
                  onClick={() => setSelected(selected === node.id ? null : node.id)}
                  onMouseEnter={() => setPointed(node.id)} onMouseLeave={() => setPointed(null)}>{content}</button>
              )
          })}
        </div>
      </div>
      <p role="status" className="why">
        {active
          ? <><strong>{active.name} neden etkileniyor?</strong> <span>{names.join(' → ')}</span>{' '}
            {first && <ColumnReasons usages={first.columnUsages} changed={changed} />}{' '}
            <Link to={`/catalog/${active.id}`}>Varlığı aç</Link></>
          : <span className="muted">Neden etkilendiğini görmek için bir varlığa bas.</span>}
      </p>
    </div>
  )
}
