import { Link } from 'react-router'
import { ErrorMessage } from '../components/ErrorMessage'
import type { Decisions } from '../hooks'
import { formatAge, riskNames } from '../labels'
import { useSession } from '../session'

export function ApprovalsPage({ decisions }: { decisions: Decisions }) {
  const { user } = useSession()
  const { items, error, reload } = decisions

  return (
    <>
      <h1>Onayını bekleyenler</h1>
      {!user!.roles.includes('Approver') && <p>Taleplere karar vermek için Onaylayıcı rolü gerekir. Rolü yönetici verir.</p>}
      {error && <ErrorMessage message={error.message} onRetry={reload} />}
      {!error && !items && <p role="status">Yükleniyor…</p>}
      {user!.roles.includes('Approver') && items?.length === 0 && (
        <p className="calm">Hepsi tamam, kararını bekleyen talep yok. Kendi taleplerine başka bir onaylayıcı karar verir.</p>
      )}
      <ul className="cards">
        {items?.map((item) => (
          <li key={item.changeRequestId} className={`panel risk-${item.risk.toLowerCase()}`}>
            <span className={`badge risk-${item.risk.toLowerCase()}`}>{riskNames[item.risk]}</span>
            <h2>{item.title}</h2>
            <p className="muted">{item.requesterEmail}, {formatAge(item.startedAt)}</p>
            <p>{item.approvalCount} / {item.requiredApprovals} onay</p>
            <Link to={`/change-requests/${item.changeRequestId}`} className="button primary" aria-label={`İncele ve karar ver: ${item.title}`}>
              İncele ve karar ver
            </Link>
          </li>
        ))}
      </ul>
    </>
  )
}
