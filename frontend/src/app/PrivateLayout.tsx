import { useGuestPreferences } from './usePreferences'
import { useQuery } from '@tanstack/react-query'
import { Navigate, Outlet, useLocation } from 'react-router'
import { sessionQuery } from '../shared/api/accountApi'
import RequestError from '../shared/components/RequestError'

export default function PrivateLayout() {
  const preferences = useGuestPreferences()
  const location = useLocation()
  const session = useQuery({
    ...sessionQuery,
    staleTime: 60000,
    refetchOnWindowFocus: 'always',
  })
  if (session.isError)
    return (
      <RequestError
        error={session.error}
        onRetry={() => void session.refetch()}
      />
    )
  if (session.isPending) return <p role="status">Перевіряємо сеанс…</p>
  if (!session.data)
    return (
      <Navigate
        to={
          '/login?' +
          new URLSearchParams({
            redirectTo: location.pathname + location.search,
          })
        }
        replace
      />
    )
  if (
    location.pathname.toLowerCase().startsWith('/admin') &&
    session.data.role === 'User'
  )
    return <Navigate to="/account/security" replace />
  return (
    <Outlet
      key={session.data.id}
      context={{ ...preferences, user: session.data }}
    />
  )
}
