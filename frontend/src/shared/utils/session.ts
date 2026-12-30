import type { QueryClient } from '@tanstack/react-query'
import { resetCsrf } from '../api/httpClient'
import { sessionQuery } from '../api/accountApi'

export function clearSession(
  client: QueryClient,
  notify = true,
  signedOut?: string,
) {
  resetCsrf()
  void client.cancelQueries({ queryKey: sessionQuery.queryKey })
  client.removeQueries({
    predicate: (query) => {
      const [scope] = query.queryKey
      return scope !== 'session' && scope !== 'categories'
    },
  })
  client.getMutationCache().clear()
  client.setQueryData(sessionQuery.queryKey, null)
  if (notify && typeof BroadcastChannel !== 'undefined') {
    const channel = new BroadcastChannel('quiboo-session')
    channel.postMessage(signedOut ? { signedOut } : 'changed')
    channel.close()
  }
}
