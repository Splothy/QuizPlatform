import { useLocation, useSearchParams } from 'react-router'
import { safeRedirect } from '../../shared/utils/safeRedirect'
import { invitation } from '../join/invite'

export function useLoginDestination() {
  const [params] = useSearchParams()
  const { hash } = useLocation()
  const destination = safeRedirect(params.get('redirectTo'))
  // Keep the invitation out of the login query string and HTTP logs.
  const invite = destination === '/join' && invitation(hash.slice(1))
  return invite ? '/join#' + (invite.key ?? invite.code) : destination
}
