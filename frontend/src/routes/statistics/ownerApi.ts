import { z } from 'zod'
import { pageOf, reportQuery, size } from './resultsApi'

const run = z.object({
  id: z.guid(),
  versionId: z.guid(),
  variant: z.int(),
  live: z.boolean(),
  catalog: z.boolean(),
  createdAt: z.string(),
  closesAt: z.string().nullable(),
  active: z.int(),
  rules: z.object({ limit: z.int().nullable(), allowFinish: z.boolean() }),
})
const person = z.object({
  id: z.guid(),
  variant: z.int(),
  name: z.string(),
  privateName: z.string().nullish(),
  started: z.int(),
  completed: z.int(),
  extra: z.int(),
  points: z.number(),
  maximum: z.number(),
  correct: z.int(),
  incorrect: z.int(),
  durationTicks: z.number(),
  bestAt: z.string().nullable(),
})
const overview = z.object({
  variants: z.array(
    z.object({
      variant: z.int(),
      count: z.int(),
      completions: z.int(),
      average: z.number().nullable(),
    }),
  ),
  copyRuns: z.int(),
  copyCompletions: z.int(),
  participants: pageOf(person),
})
export type Person = z.infer<typeof person>
export type Run = z.infer<typeof run>
export const runsQuery = (user: string, id: string, page: number) =>
  reportQuery(
    user,
    '/quizzes/' + id + '/runs?pageSize=' + size + '&page=' + page,
    pageOf(run),
  )
export const overviewQuery = (
  user: string,
  id: string,
  page: number,
  variant: number,
  runId?: string,
) => {
  const filter = runId
    ? '&runId=' + runId
    : variant
      ? '&variant=' + variant
      : ''
  return reportQuery(
    user,
    '/quizzes/' +
      id +
      '/statistics?pageSize=' +
      size +
      '&page=' +
      page +
      filter,
    overview,
  )
}
