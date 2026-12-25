import type { Team, TeamSubscription } from '../api'
import { useAction, useLoad } from '../hooks'
import { useSession } from '../session'
import { ErrorMessage } from './ErrorMessage'
import { Icon } from './Icon'

// Team names are plain text, and the services compare them without case.
const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()

function useSubscriptions() {
  const { request } = useSession()
  const { data, error, reload } = useLoad<TeamSubscription[]>('/api/team-subscriptions')
  const action = useAction(reload)

  const find = (team: string) => data?.find((item) => same(item.team, team))
  function toggle(team: string) {
    const subscription = find(team)
    void action.run(() => subscription
      ? request(`/api/team-subscriptions/${subscription.id}`, { method: 'DELETE' })
      : request('/api/team-subscriptions', { method: 'POST', body: { team } }))
  }
  return { subscriptions: data, loadError: error, reload, find, toggle, busy: action.busy, error: action.error }
}

/** All teams of the catalog, and which of them the user follows. */
export function FollowedTeams() {
  const { subscriptions, loadError, reload, find, toggle, busy, error } = useSubscriptions()
  const teams = useLoad<Team[]>('/api/assets/teams')
  const failed = loadError ?? teams.error

  if (failed) return <ErrorMessage message={failed.message} onRetry={() => { reload(); teams.reload() }} />
  if (!subscriptions || !teams.data) return <p role="status">Yükleniyor…</p>

  const names = teams.data.map((team) => team.name)
  // Also the followed teams that have no asset anymore, or the user could not leave them.
  const all = [...names, ...subscriptions.map((item) => item.team).filter((team) => !names.some((name) => same(name, team)))]
    .sort((a, b) => a.localeCompare(b, 'tr'))
  return (
    <>
      {all.length === 0 && <p>Katalogda henüz ekip yok.</p>}
      <div className="chips types" role="group" aria-label="Ekipler">
        {all.map((team) => (
          <button key={team} type="button" aria-pressed={!!find(team)} disabled={busy} onClick={() => toggle(team)}>
            <Icon name={find(team) ? 'check' : 'plus'} />{team}
          </button>
        ))}
      </div>
      {error && <ErrorMessage message={error} />}
    </>
  )
}

/** Shows nothing when it is not known whether the user follows the team: the page is about something else. */
export function FollowTeam({ team }: { team: string }) {
  const { subscriptions, find, toggle, busy, error } = useSubscriptions()
  if (!subscriptions) return null

  return (
    <div className="chips types">
      <button type="button" aria-pressed={!!find(team)} disabled={busy} onClick={() => toggle(team)}>
        <Icon name={find(team) ? 'check' : 'bell'} />{team} ekibini takip {find(team) ? 'ediyorsun' : 'et'}
      </button>
      {error && <ErrorMessage message={error} />}
    </div>
  )
}
