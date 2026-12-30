import { queryOptions } from '@tanstack/react-query'
import { z } from 'zod'
import { get } from '../../shared/api/httpClient'
import { answerSchema } from '../attempt/attemptApi'

const id = z.guid()
const option = z.object({
  id,
  text: z.string().nullish(),
  image: z.object({ alt: z.string().nullish() }).nullish(),
})
const detail = z.object({
  id,
  type: z.string(),
  text: z.string().nullish(),
  answer: answerSchema.nullish(),
  elapsedMs: z.number(),
  options: z.array(option).nullish(),
  score: z
    .object({
      correct: z.boolean().nullable(),
      points: z.number(),
      maximum: z.number(),
    })
    .nullish(),
  key: z
    .object({
      correct: z.array(id).optional(),
      accepted: z.array(z.string()).optional(),
      order: z.array(id).optional(),
      pairs: z.array(z.object({ id, match: z.string() })).optional(),
    })
    .nullish(),
})
const vote = z.object({ id, votes: z.int(), percent: z.number() })
export const distribution = z.object({
  labels: z
    .array(
      z.object({
        id,
        number: z.int(),
        type: z.string(),
        text: z.string().nullish(),
        options: z.array(option).nullish(),
      }),
    )
    .nullish(),
  polls: z.array(
    z.object({
      questionId: id,
      anonymous: z.boolean(),
      total: z.int(),
      ended: z.boolean(),
      closesAt: z.string().nullish(),
      distribution: z.array(vote).nullish(),
    }),
  ),
  questions: z.array(
    z.object({
      question: id,
      total: z.int(),
      correct: z.int(),
      percent: z.number(),
    }),
  ),
  choices: z.array(
    z.object({ question: id, choice: id, votes: z.int(), percent: z.number() }),
  ),
})
const score = { points: z.number().nullish(), maximum: z.number().nullish() }
const result = z.object({
  ...score,
  thanks: z.boolean(),
  percent: z.number().nullish(),
  available: z.boolean().optional(),
  quizTitle: z.string().nullish(),
  quizId: id.optional(),
  participantId: id.optional(),
  runId: id.optional(),
  catalog: z.boolean().optional(),
  live: z.boolean().optional(),
  finishedAt: z.string().optional(),
  durationMs: z.number().optional(),
  variant: z.int().optional(),
  bestAt: z.string().nullish(),
  bestPoints: z.number().nullish(),
  bestDurationMs: z.number().optional(),
  completed: z.int().optional(),
  showBoard: z.boolean().optional(),
  canRetry: z.boolean().optional(),
  name: z.string().nullish(),
  place: z.int().nullish(),
  correct: z.int().nullish(),
  incorrect: z.int().nullish(),
  details: z.array(detail).nullish(),
  statistics: distribution.nullish(),
})
export type Detail = z.infer<typeof detail>
export type Result = z.infer<typeof result>
export type Distribution = z.infer<typeof distribution>
export const size = 10
export const pageOf = <T>(schema: z.ZodType<T>) =>
  z.object({ items: z.array(schema), total: z.int() })
const history = pageOf(
  z.object({ id, finishedAt: z.string(), startedAt: z.string(), ...score }),
)
export const board = pageOf(
  z.object({
    place: z.int(),
    name: z.string(),
    points: z.number(),
    maximum: z.number(),
    durationMs: z.number(),
    averageMs: z.number().nullable(),
    percent: z.number(),
  }),
)
export function reportQuery<T>(
  user: string,
  path: string,
  schema: z.ZodType<T>,
) {
  return queryOptions({
    queryKey: ['reports', user, path],
    queryFn: async ({ signal }) => schema.parse(await get(path, signal)),
    gcTime: 0,
    refetchOnWindowFocus: false,
  })
}
export const resultQuery = (user: string, id: string, owner: boolean) =>
  reportQuery(user, '/attempts/' + id + (owner ? '/report' : '/result'), result)
export const historyQuery = (user: string, id: string, page: number) =>
  reportQuery(
    user,
    '/participants/' + id + '/attempts?pageSize=' + size + '&page=' + page,
    history,
  )
const formatter = new Intl.DateTimeFormat('uk-UA', {
  dateStyle: 'short',
  timeStyle: 'medium',
})
export function date(value: string) {
  return formatter.format(new Date(value))
}
export function elapsed(ms: number) {
  const seconds = Math.floor(ms / 1000)
  return seconds >= 60
    ? Math.floor(seconds / 60) + ' хв ' + (seconds % 60) + ' с'
    : (ms / 1000).toLocaleString('uk-UA', { maximumFractionDigits: 2 }) + ' с'
}
export const percent = (n: number) =>
  n.toLocaleString('uk-UA', { maximumFractionDigits: 2 }) + '%'
