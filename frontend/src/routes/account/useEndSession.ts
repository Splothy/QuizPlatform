import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { clearSession } from '../../shared/utils/session'
import { forgetDrafts } from '../../shared/utils/localDrafts'
export function useEndSession(owner: string) {
  const client = useQueryClient()
  const navigate = useNavigate()
  return async (message: string) => {
    await forgetDrafts(owner).catch(() => {})
    await navigate('/login', {
      replace: true,
      state: { message },
      flushSync: true,
    })
    clearSession(client, true, owner)
  }
}
