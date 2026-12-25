import type { ChangeRequest } from '../api'
import type { RequestState } from '../labels'

const position = { draft: 0, submitted: 1, pending: 2, approved: 3, rejected: 3, cancelled: 3 }

/** The way of a request from the draft to the result, and where it is now. */
export function RequestTrack({ request, state, small = false }: { request: ChangeRequest; state: RequestState; small?: boolean }) {
  const current = position[state.key]
  const failed = state.key === 'rejected' || state.key === 'cancelled'
  const steps = ['Taslak', 'Gönderildi', 'Onay', current === 3 ? state.label : 'Sonuç']

  function look(step: number) {
    if (step === current) return failed ? 'failed' : state.key === 'approved' ? 'done' : 'current'
    // A draft that was cancelled never took the steps between.
    if (step > current || (state.key === 'cancelled' && step > 0 && !request.submittedAt)) return ''
    return 'done'
  }

  if (small) {
    return <span className="track small" aria-hidden="true">{steps.map((name, step) => <i key={name} className={look(step)} />)}</span>
  }
  return (
    <ol className="track" aria-label="Aşama">
      {steps.map((name, step) => (
        <li key={name} className={look(step)} aria-current={step === current ? 'step' : undefined}>{name}</li>
      ))}
    </ol>
  )
}
