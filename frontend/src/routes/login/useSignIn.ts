import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useLoginDestination } from './useLoginDestination'
import { useQueryClient } from '@tanstack/react-query'
import {
  logout,
  sessionQuery,
  type LoginStep,
} from '../../shared/api/accountApi'
import { clearSession } from '../../shared/utils/session'
import { safeRedirect } from '../../shared/utils/safeRedirect'

export function useSignIn(returnPath?: string) {
  const [step, setStep] = useState<LoginStep>()
  const redirectTo = useLoginDestination()
  const navigate = useNavigate()
  const client = useQueryClient()
  async function finish(next: LoginStep) {
    clearSession(client)
    if (next !== 'authenticated') {
      setStep(next)
      return
    }
    const destination = safeRedirect(returnPath ?? redirectTo)
    if (destination === '/' || destination.startsWith('/join#'))
      await client.fetchQuery(sessionQuery)
    await navigate(destination, { replace: true })
  }
  async function cancel() {
    await logout()
    clearSession(client)
    setStep(undefined)
    await navigate('/login', { replace: true })
  }
  return { step, finish, cancel }
}
