import { z } from 'zod'
import { get, post, request } from '../../shared/api/httpClient'
import { nextSchema, profileTypes } from '../../shared/api/accountApi'

const name = z
  .string()
  .trim()
  .min(1, 'Заповни поле')
  .max(100, 'До 100 символів')
export const profileSchema = z.object({
  firstName: name,
  lastName: name,
  nickname: z.string().trim().min(1, 'Вкажи нікнейм'),
  profileType: z.enum(profileTypes),
})
export const signupSchema = profileSchema
  .extend({
    email: z.email('Перевір адресу пошти').max(254),
    password: z.string().min(12, 'Потрібно щонайменше 12 символів').max(128),
    confirm: z.string(),
  })
  .refine((values) => values.password === values.confirm, {
    path: ['confirm'],
    message: 'Паролі не збігаються',
  })
export type Profile = z.infer<typeof profileSchema>
export type Registration = Profile & { email: string; password: string }
export type Factor = { code: string; recovery: boolean }
const sent = z.object({ requestId: z.string().min(1) })
const nickname = z.object({ nickname: z.string() })
const setup = z.object({
  key: z.string().min(1),
  uri: z.string().startsWith('otpauth://totp/'),
})
const enabled = z.object({ recoveryCodes: z.array(z.string().min(1)).min(1) })
const result = z.object({
  mode: z.enum([
    'login',
    'register',
    'restore',
    'link',
    'password',
    'email-change',
    'delete',
  ]),
  firstName: z.string().nullish(),
  lastName: z.string().nullish(),
})
export type GoogleMode = z.infer<typeof result>['mode']

export async function suggestNickname(firstName: string, signal: AbortSignal) {
  return nickname.parse(
    await request('/auth/nickname-suggestion', {
      method: 'POST',
      data: { firstName },
      signal,
    }),
  ).nickname
}
export async function registerAccount(values: Registration) {
  return sent.parse(await post('/auth/register', values)).requestId
}
export function verifyEmail(
  requestId: string,
  input:
    | { code: string; password?: string }
    | { nickname: string; continuation: string },
) {
  return post('/auth/verify-email', { requestId, ...input })
}
export async function forgotPassword(email: string) {
  return sent.parse(await post('/auth/forgot-password', { email })).requestId
}
export function resetPassword(
  requestId: string,
  code: string,
  password: string,
) {
  return post('/auth/reset-password', { requestId, code, password })
}
export function restoreAccount(
  proof: Partial<Factor> & { password?: string },
  email?: string,
) {
  return post('/auth/restore', { email, proof })
}
export async function getGoogleResult(signal: AbortSignal) {
  return result.parse(await get('/auth/google/result', signal))
}
export async function completeGoogle(profile?: Profile) {
  return nextSchema.parse(await post('/auth/google/complete', profile)).next
}
export async function setupFactor() {
  return setup.parse(await post('/auth/2fa/setup'))
}
export async function enableFactor(code: string) {
  return enabled.parse(await post('/auth/2fa/enable', { code })).recoveryCodes
}
export function disableFactor(proof: Factor) {
  return post('/auth/2fa/disable', proof)
}
