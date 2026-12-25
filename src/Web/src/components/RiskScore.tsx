import type { Impact } from '../api'
import { describeReason, neededApprovals } from '../labels'

/** The points and where they come from. Every reason is one part of the bar. */
export function RiskScore({ impact: { risk, score, reasons, missingAssets, missingColumns } }: { impact: Impact }) {
  if (typeof score !== 'number' || !reasons) {
    const isIncomplete = missingAssets.length > 0 || Boolean(missingColumns?.length)
    return <p className="muted">{isIncomplete && 'Katalogda olmayanların etkisi bilinemediği için puan verilmedi. '}{neededApprovals(risk)}</p>
  }

  return (
    <div className={`score risk-${risk.toLowerCase()}`}>
      <p className="points"><strong>{score}</strong><span className="muted">/100</span></p>
      <div className="score-detail">
        <div className="score-bar" aria-hidden="true">
          {reasons.map((reason) => <span key={reason.kind} style={{ width: `${reason.points}%` }} />)}
        </div>
        {reasons.length > 0 && (
          <ul aria-label="Puanın nedenleri">
            {reasons.map((reason) => (
              <li key={reason.kind}><span>{describeReason(reason.kind, reason.count)}</span> <strong>+{reason.points}</strong></li>
            ))}
          </ul>
        )}
        <p className="muted">{neededApprovals(risk)} Puan bir olasılık değildir, kuralların toplamıdır.</p>
      </div>
    </div>
  )
}
