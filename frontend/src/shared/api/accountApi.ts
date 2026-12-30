import { queryOptions } from '@tanstack/react-query'
import { z } from 'zod'
import { get, HttpError, post } from './httpClient'

export const profileTypes = ['Personal', 'Teacher', 'Student'] as const
const accountSchema = z.object({
  id: z.string(),
  email: z.string(),
  firstName: z.string(),
  lastName: z.string(),
  profileType: z.enum(profileTypes),
  googleLinked: z.boolean(),
  hasPassword: z.boolean(),
  nickname: z.string(),
  avatar: z.int().min(0).max(3).default(0),
  role: z.enum(['User', 'Admin', 'SuperAdmin']),
  twoFactorEnabled: z.boolean(),
})
export type Account = z.infer<typeof accountSchema>
export const nextSchema = z.object({
  next: z.enum(['authenticated', '2fa', 'setup']),
})
export type LoginStep = z.infer<typeof nextSchema>['next']

export const sessionQuery = queryOptions({
  queryKey: ['session'],
  queryFn: async ({ signal }) => {
    try {
      const session = await get('/auth/session', signal)
      return session === undefined ? null : accountSchema.parse(session)
    } catch (error) {
      if (error instanceof HttpError && [401, 403].includes(error.status))
        return null
      throw error
    }
  },
  staleTime: 0,
  gcTime: 0,
})

export async function login(email: string, password: string) {
  return nextSchema.parse(await post('/auth/login', { email, password })).next
}

export async function verifyFactor(code: string, recovery: boolean) {
  return nextSchema.parse(await post('/auth/2fa', { code, recovery })).next
}

export async function logout() {
  await post('/auth/logout')
}
