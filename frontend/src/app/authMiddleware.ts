import type { QueryClient } from '@tanstack/react-query'
import { redirect, type MiddlewareFunction } from 'react-router'
import { sessionQuery, type Account } from '../shared/api/accountApi'
import { clearSession } from '../shared/utils/session'
import { safeRedirect } from '../shared/utils/safeRedirect'

export function requireUser(
  client: QueryClient,
  roles?: Account['role'][],
): MiddlewareFunction {
  return async ({ request }) => {
    const account = await client.fetchQuery(sessionQuery)
    if (!account) {
      clearSession(client, false)
      const url = new URL(request.url)
      const query = new URLSearchParams({
        redirectTo: url.pathname + url.search,
      })
      throw redirect('/login?' + query)
    }
    if (roles && !roles.includes(account.role))
      throw redirect('/account/security')
  }
}

export function guestOnly(client: QueryClient): MiddlewareFunction {
  return async ({ request }) => {
    if (await client.fetchQuery(sessionQuery)) {
      throw redirect(
        safeRedirect(new URL(request.url).searchParams.get('redirectTo')),
      )
    }
  }
}
