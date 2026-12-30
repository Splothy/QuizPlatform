import { z } from 'zod'
import { field } from './adminApi'
export const labels = {
  quizLimit: 'Квізи',
  questionLimit: 'Запитання на квіз',
  storageMb: 'Сховище, МБ',
  playerLimit: 'Гравці в кімнаті',
}
const limits = z.object({
  quizLimit: z.int(),
  questionLimit: z.int(),
  storageMb: z.int(),
  playerLimit: z.int(),
})
export const overrides = z.object({
  quizLimit: z.int().nullable(),
  questionLimit: z.int().nullable(),
  storageMb: z.int().nullable(),
  playerLimit: z.int().nullable(),
})
export const settings = z.object({
  defaults: limits,
  adminMaximum: limits,
  concurrentGames: z.int(),
  invitationDays: z.int(),
  detailRetentionDays: z.int(),
  registrationEnabled: z.boolean(),
  maintenance: z.boolean(),
  loginAttempts: z.int(),
  lockoutMinutes: z.int(),
})
export const limitKeys = limits.keyof().options
export function limitsFrom(data: FormData, prefix = '') {
  return Object.fromEntries(
    limitKeys.map((key) => [key, Number(field(data, prefix + key)) || null]),
  )
}
