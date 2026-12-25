import { useCallback, useEffect, useState } from 'react'
import type { ApiError, ApprovalSummary, ChangeRequest, NotificationPage, Page } from './api'
import { useSession } from './session'

type Result<T> = { key: string; data?: T; error?: ApiError }

/**
 * Loads data and loads it again when the path or the version changes. Without a path nothing is loaded.
 * After reload() the old data stays visible until the new data is there.
 */
export function useLoad<T>(path: string | null, version = '') {
  const { request } = useSession()
  const [attempt, setAttempt] = useState(0)
  const [result, setResult] = useState<Result<T> | null>(null)
  const key = `${path} ${version}`

  useEffect(() => {
    if (!path) return
    const controller = new AbortController()
    request<T>(path, { signal: controller.signal })
      .then((data) => setResult({ key, data }))
      .catch((error: ApiError) => {
        // Something else was asked for in the meantime.
        if (!controller.signal.aborted) setResult({ key, error })
      })
    return () => controller.abort()
  }, [request, path, key, attempt])

  const reload = useCallback(() => setAttempt((count) => count + 1), [])
  // An answer to an earlier question must not be shown as the answer to this one.
  const current = path && result?.key === key ? result : null
  return { data: current?.data, error: current?.error, reload }
}

/** Runs one change at a time. Afterwards the data is loaded again, also when the change failed. */
export function useAction(reload: () => void) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function run(change: () => Promise<unknown>) {
    setBusy(true)
    setError(null)
    try {
      await change()
    } catch (reason) {
      setError((reason as Error).message)
    }
    setBusy(false)
    reload()
  }

  return { busy, error, run }
}

/** Follows a value after it stopped changing for a moment, so that not every letter is a request. */
export function useDebounced(value: string) {
  const [settled, setSettled] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setSettled(value), 300)
    return () => clearTimeout(timer)
  }, [value])
  return settled
}

const idsOf = (name: string, ids: string[]) => ids.map((id) => `${name}=${id}`).join('&')

/** Loads the approvals of the given requests. A request without an approval is missing in the result. */
export function useApprovals(requests: ChangeRequest[]) {
  // The owner can cancel a request, and then its approval does not matter anymore.
  const ids = [...new Set(requests.filter((item) => item.status === 'Submitted').map((item) => item.id))]
  const { data, error, reload } = useLoad<Page<ApprovalSummary>>(
    ids.length > 0 ? `/api/approvals?pageSize=100&${idsOf('changeRequestId', ids)}` : null)

  const byRequest = ids.length === 0
    ? new Map<string, ApprovalSummary>()
    : data && new Map(data.items.map((item) => [item.changeRequestId, item]))
  return { byRequest, error, reload }
}

/** How many notifications the user has not read. Unknown is shown like none, because it is only a hint. */
export function useUnreadCount() {
  const { data, reload } = useLoad<NotificationPage>('/api/notifications?unreadOnly=true&pageSize=1')
  return { count: data?.unreadCount ?? 0, reload }
}

/** Runs the action once a minute, as long as somebody can see the page. */
export function useEveryMinute(action: () => void) {
  useEffect(() => {
    const timer = setInterval(() => { if (!document.hidden) action() }, 60_000)
    return () => clearInterval(timer)
  }, [action])
}

export type Decisions = { items?: ApprovalSummary[]; error?: ApiError; reload: () => void }

/** What waits for a decision of the user, the oldest first. */
export function useDecisions(): Decisions {
  const isApprover = useSession().user?.roles.includes('Approver') ?? false
  const approvals = useLoad<Page<ApprovalSummary>>(isApprover ? '/api/approvals?awaitingMe=true&pageSize=50' : null)
  const ids = approvals.data?.items.map((item) => item.changeRequestId) ?? []
  // The approval of a cancelled request stays open, so the requests have to be asked too.
  const requests = useLoad<Page<ChangeRequest>>(
    ids.length > 0 ? `/api/change-requests?status=Submitted&pageSize=50&${idsOf('id', ids)}` : null)

  const reload = useCallback(() => {
    approvals.reload()
    requests.reload()
  }, [approvals.reload, requests.reload])

  const error = approvals.error ?? requests.error
  if (!isApprover) return { items: [], reload }
  if (error || !approvals.data || (ids.length > 0 && !requests.data)) return { error, reload }
  const open = new Set(requests.data?.items.map((item) => item.id))
  return { items: approvals.data.items.filter((item) => open.has(item.changeRequestId)).reverse(), reload }
}
