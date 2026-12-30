import { z } from 'zod'
import { question, answerSchema, feedback } from '../attempt/attemptApi'
import { get, request } from '../../shared/api/httpClient'

export const event = z.object({ runId: z.guid(), revision: z.int() })
const seat = z.object({
  id: z.guid(),
  name: z.string(),
  avatar: z.array(z.string()),
})
export const roster = z.array(
  seat.extend({
    removed: z.boolean(),
    blocked: z.boolean(),
    online: z.boolean(),
  }),
)
export const lobbyChange = event.extend({
  updated: z.array(seat),
  removed: z.array(z.guid()),
})
export const progressChange = event.extend({
  answered: z.int(),
  total: z.int(),
})
const liveQuestion = question.pick({
  id: true,
  type: true,
  anonymous: true,
  singleChoice: true,
  text: true,
  image: true,
  options: true,
  matches: true,
})
const snapshot = event.extend({
  host: z.boolean(),
  seatId: z.guid().nullish(),
  capacity: z.int().nullish(),
  phase: z.enum([
    'lobby',
    'question',
    'review',
    'board',
    'finished',
    'cancelled',
  ]),
  title: z.string(),
  position: z.int(),
  total: z.int(),
  lateJoin: z.boolean(),
  individual: z.boolean(),
  serverNow: z.string(),
  deadline: z.string().nullish(),
  pausedAt: z.string().nullish(),
  invitation: z.object({ code: z.string(), key: z.guid() }).nullish(),
  lobby: z.array(seat).nullish(),
  progress: z.object({ answered: z.int(), total: z.int() }).nullish(),
  question: liveQuestion.nullish(),
  saved: z
    .object({
      revision: z.int(),
      requestId: z.guid(),
      confirmed: z.boolean(),
      answer: answerSchema.nullish(),
    })
    .nullish(),
  distribution: z
    .object({
      total: z.int(),
      counts: z.array(z.object({ id: z.guid(), votes: z.int() })).nullish(),
      key: feedback.shape.key.nullish(),
      summary: z
        .object({ correct: z.int(), partial: z.int(), incorrect: z.int() })
        .nullish(),
    })
    .nullish(),
  personal: z
    .object({
      points: z.number(),
      maximum: z.number(),
      place: z.int().nullish(),
      podium: z.boolean(),
      correct: z.boolean().nullish(),
      counts: z.object({ correct: z.int(), wrong: z.int() }).nullish(),
    })
    .nullish(),
  board: z
    .array(
      z.object({
        place: z.int(),
        name: z.string(),
        avatar: z.array(z.string()),
        points: z.number(),
      }),
    )
    .nullish(),
  resultId: z.guid().nullish(),
  thanks: z.boolean(),
})
export type Room = z.infer<typeof snapshot> & { offset: number }
export type LobbyChange = z.infer<typeof lobbyChange>
export type ProgressChange = z.infer<typeof progressChange>
export const over = (room: Room) =>
  room.phase === 'finished' || room.phase === 'cancelled'
export const path = (id: string) => '/runs/' + id
export async function readRoom(id: string, signal: AbortSignal) {
  const start = Date.now()
  const room = snapshot.parse(await get(path(id) + '/live', signal))
  if (room.runId !== id) throw Error('Інша кімната')
  return {
    ...room,
    offset: Date.parse(room.serverNow) - (start + Date.now()) / 2,
  }
}
export type Action =
  | { name: 'start' | 'next' }
  | { name: 'rotate'; previous: string }
  | { name: 'late-join'; enabled: boolean }
  | { name: 'remove' | 'block' | 'unblock'; seatId: string }
  | { name: 'close-question'; questionId: string; confirm: boolean }
const response = z.union([
  z.object({ confirmationRequired: z.literal(true), unanswered: z.int() }),
  z.object({ accepted: z.literal(true), revision: z.int() }),
])
export async function control(room: Room, { name, ...body }: Action) {
  return response.parse(
    await request(path(room.runId) + '/' + name, {
      method: 'POST',
      data: { revision: room.revision, ...(name === 'rotate' ? {} : body) },
      signal: AbortSignal.timeout(15000),
    }),
  )
}
export const ack = z.object({ accepted: z.literal(true), revision: z.int() })
