import { queryOptions } from '@tanstack/react-query'
import { z } from 'zod'
import { get, post } from './httpClient'

export const rulesSchema = z.object({
  versionId: z.string(),
  remaining: z.int().nonnegative().nullable(),
  questionCount: z.int().nonnegative(),
  durationSeconds: z.int().nonnegative().nullable(),
  active: z
    .object({
      id: z.string(),
      epoch: z.int().positive(),
      sameDevice: z.boolean(),
    })
    .nullable(),
  votingClosed: z.boolean(),
  rules: z.object({
    limit: z.int().positive().nullable(),
    free: z.boolean(),
    game: z.boolean(),
    showBoard: z.boolean(),
    reveal: z.enum(['question', 'finish', 'closed', 'never']),
  }),
})
export type Rules = z.infer<typeof rulesSchema>

const boardSchema = z.object({
  items: z.array(
    z.object({
      place: z.int().positive(),
      name: z.string(),
      percent: z.number(),
      averageMs: z.number().nullable(),
      points: z.number(),
      maximum: z.number(),
    }),
  ),
  pageNumber: z.int().positive(),
  pageSize: z.int().positive(),
  total: z.int().nonnegative(),
})

const previewSchema = z.object({
  versionId: z.string(),
  limit: z.int().nonnegative(),
  questions: z.array(
    z.object({
      id: z.string(),
      text: z.string().nullable(),
      image: z.object({ alt: z.string().nullable() }).nullable(),
    }),
  ),
})
export type CopyPreview = z.infer<typeof previewSchema>

function path(id: string) {
  return '/quizzes/' + encodeURIComponent(id)
}

export function rulesQuery(id: string, accountId: string | null) {
  return queryOptions({
    queryKey: ['publication', id, accountId, 'rules'],
    queryFn: async ({ signal }) =>
      rulesSchema.parse(await get(path(id) + '/rules', signal)),
    staleTime: 0,
    gcTime: 0,
    refetchOnWindowFocus: false,
  })
}

export function leaderboardQuery(id: string, accountId: string, page: number) {
  return queryOptions({
    queryKey: ['publication', id, accountId, 'board', page],
    queryFn: async ({ signal }) =>
      boardSchema.parse(
        await get(path(id) + '/leaderboard?pageSize=10&page=' + page, signal),
      ),
    staleTime: 15000,
    gcTime: 0,
  })
}

export function copyPreviewQuery(id: string) {
  return queryOptions({
    queryKey: ['publication', id, 'duplicate-preview'],
    queryFn: async ({ signal }) =>
      previewSchema.parse(await get(path(id) + '/duplicate-preview', signal)),
    gcTime: 0,
    refetchOnWindowFocus: false,
  })
}

export async function duplicate(
  id: string,
  versionId: string,
  questionIds: string[],
) {
  const result = await post(path(id) + '/duplicate', { versionId, questionIds })
  return z.object({ id: z.string() }).parse(result).id
}

export async function report(quizId: string, reason: string, comment: string) {
  await post('/reports', { quizId, reason, comment: comment.trim() || null })
}
