import type { ChangedAsset, ColumnUsage } from '../api'
import { formatAge } from '../labels'

/** Which changed columns an asset uses. Nothing when it is affected for another reason. */
export function ColumnReasons({ usages, changed }: { usages?: ColumnUsage[] | null; changed: ChangedAsset[] }) {
  return usages?.map(({ assetId, columns, unknown }) => (
    <small key={assetId} className="reasons">
      {/* With one table it is clear whose columns these are. */}
      {changed.length > 1 && <span className="muted">{changed.find((asset) => asset.id === assetId)?.name}</span>}
      {columns.map((column) => (
        <span key={column.name}>
          {column.name}
          {column.lastSeenAt && <span className="muted" title="Sorgularda son görülme">, {formatAge(column.lastSeenAt)}</span>}
        </span>
      ))}
      {unknown && <span className="unsure" title="Hangi kolonları kullandığı bilinmiyor">{columns.length > 0 ? 'başka kolonları belirsiz' : 'Kolonları belirsiz'}</span>}
    </small>
  ))
}
