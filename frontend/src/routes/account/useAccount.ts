import { useOutletContext } from 'react-router'
import type { Preferences } from '../../app/usePreferences'
import type { Account } from '../../shared/api/accountApi'
export function useAccount() {
  return useOutletContext<Preferences & { user: Account }>()
}
