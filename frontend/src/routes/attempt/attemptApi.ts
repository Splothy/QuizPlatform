import { z } from 'zod'
import { request } from '../../shared/api/httpClient'

const image = z
  .object({ assetId: z.guid(), alt: z.string().nullish() })
  .nullish()
export const answerSchema = z.object({
  selected: z.array(z.guid()).nullish(),
  text: z.string().nullish(),
  matches: z.record(z.guid(), z.string()).nullish(),
})
export const question = z.object({
  id: z.guid(),
  type: z.enum([
    'single',
    'multiple',
    'boolean',
    'text',
    'order',
    'matching',
    'poll',
  ]),
  text: z.string().nullish(),
  image,
  anonymous: z.boolean(),
  singleChoice: z.boolean(),
  revision: z.int(),
  answered: z.boolean(),
  confirmed: z.boolean(),
  answer: answerSchema.nullish(),
  requestId: z.guid().nullish(),
  points: z.number(),
  options: z.array(
    z.object({ id: z.guid(), text: z.string().nullish(), image }),
  ),
  matches: z.array(z.string()),
})
const clock = z.object({
  serverNow: z.string(),
  deadlineUtc: z.string().nullish(),
  disconnectAt: z.string(),
})
export const feedback = z.object({
  questionId: z.guid(),
  key: z.object({
    correct: z.array(z.guid()).optional(),
    accepted: z.array(z.string()).optional(),
    order: z.array(z.guid()).optional(),
    pairs: z.array(z.object({ id: z.guid(), match: z.string() })).optional(),
  }),
})
const view = clock.extend({
  attemptId: z.guid(),
  epoch: z.int(),
  free: z.boolean(),
  position: z.int(),
  total: z.int(),
  questionDeadlineUtc: z.string().nullish(),
  deadline: z.string().nullish(),
  question,
  progress: z
    .array(z.object({ questionId: z.guid(), answered: z.boolean() }))
    .nullish(),
})
const ended = z.object({ attemptId: z.guid(), finishedAt: z.string() })
const response = z.union([
  ended,
  view,
  clock.extend({
    confirmationRequired: z.literal(true),
    skipped: z.array(z.object({ id: z.guid(), number: z.int() })),
  }),
  clock.extend({ epoch: z.int() }).strict(),
])
export type Answer = z.infer<typeof answerSchema>
export type Question = z.infer<typeof question>
export type View = z.infer<typeof view> & { offset: number }
export type Feedback = z.infer<typeof feedback>
export type Auth = { id: string; tabId: string; epoch: number }

export function headers(auth: Auth) {
  return { 'X-Quiz-Tab': auth.tabId, 'X-Quiz-Epoch': String(auth.epoch) }
}
export async function command(
  auth: Auth,
  path: string,
  signal: AbortSignal,
  data?: unknown,
) {
  const raw = await request('/attempts/' + auth.id + '/' + path, {
    headers: headers(auth),
    method: data === undefined ? 'GET' : 'POST',
    data,
    signal,
  })
  const result = response.parse(raw)
  if ('attemptId' in result && result.attemptId !== auth.id)
    throw Error('Unexpected attempt')
  const review = z.object({ feedback: feedback.nullish() }).parse(raw).feedback
  return { result, review }
}

// A duplicated tab can inherit sessionStorage. Only a reload reuses the stored ID.
let currentTab: string | undefined
export function tabId() {
  if (currentTab) return currentTab
  const id = crypto.randomUUID()
  try {
    const nav = performance.getEntriesByType?.('navigation')[0]
    const reload = nav && 'type' in nav && nav.type === 'reload'
    currentTab = (reload && sessionStorage.getItem('quiboo.tab')) || id
    sessionStorage.setItem('quiboo.tab', currentTab)
  } catch {
    currentTab = id
  }
  return currentTab
}
export function rememberEpoch(id: string, epoch: number) {
  try {
    sessionStorage.setItem('attempt.' + id, String(epoch))
  } catch {
    /* Server verifies ownership. */
  }
}
export function readEpoch(id: string) {
  try {
    return Number(sessionStorage.getItem('attempt.' + id)) || 1
  } catch {
    return 1
  }
}
