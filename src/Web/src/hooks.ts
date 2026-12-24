import { useCallback, useEffect, useState } from 'react'
import type { ApiError } from './api'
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
