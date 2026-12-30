import { test, expect, vi, afterEach } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { http, HttpResponse } from 'msw'
import { server } from './api'
import { answerWriter, type Draft } from '../src/routes/join/answerWriter'
import {
  connect,
  mergeProgress,
  type Connection,
} from '../src/routes/join/lobbyConnection'
import type { Room } from '../src/routes/join/liveApi'
import HostQuestion from '../src/routes/join/HostQuestion'
import LiveResults from '../src/routes/join/LiveResults'

const sockets = vi.hoisted(
  () =>
    new Array<{
      handlers: Map<string, (data: unknown) => void>
      close: () => void
      stop: () => Promise<void>
    }>(),
)
vi.mock('@microsoft/signalr', () => ({
  HttpTransportType: { WebSockets: 1 },
  LogLevel: { None: 0 },
  HubConnectionBuilder: class {
    handlers = new Map<string, (data: unknown) => void>()
    close = () => {}
    withUrl() {
      return this
    }
    configureLogging() {
      return this
    }
    build() {
      sockets.push(this)
      return this
    }
    start() {
      return Promise.resolve()
    }
    stop = vi.fn(() => Promise.resolve())
    on(type: string, fn: (data: unknown) => void) {
      this.handlers.set(type, fn)
    }
    onclose(fn: () => void) {
      this.close = fn
    }
  },
}))
const id = crypto.randomUUID(),
  q = crypto.randomUUID(),
  o = crypto.randomUUID()
const event = { runId: id, revision: 5 }
const room: Room = {
  ...event,
  phase: 'question',
  position: 1,
  total: 2,
  title: 'Географія',
  host: true,
  serverNow: new Date().toISOString(),
  offset: 0,
  lateJoin: false,
  individual: true,
  thanks: false,
  question: {
    id: q,
    type: 'single',
    text: 'Столиця?',
    options: [{ id: o, text: 'Київ' }],
    matches: [],
    singleChoice: false,
    anonymous: false,
  },
}
const route = '*/api/runs/' + id
afterEach(() => {
  sockets.length = 0
})
test('лічильник оновлюється тільки в поточному запитанні ведучого', () => {
  const delta = { ...event, answered: 3, total: 5 }
  expect(mergeProgress(room, delta).progress).toEqual({ answered: 3, total: 5 })
  expect(mergeProgress(room, { ...delta, revision: 4 })).toBe(room)
  expect(mergeProgress(room, { ...delta, runId: q })).toBe(room)
  expect(
    mergeProgress({ ...room, host: false }, delta).progress,
  ).toBeUndefined()
  expect(
    mergeProgress({ ...room, phase: 'review' }, delta).progress,
  ).toBeUndefined()
})
test('Ready, локальні події, об’єднання змін та фінал після розриву', async () => {
  let reads = 0,
    tokens = 0
  let finish = false
  let unlock = () => {}
  const first = new Promise<void>((resolve) => {
    unlock = resolve
  })
  server.use(
    http.post(route + '/live-token', () =>
      HttpResponse.json({ accessToken: String(++tokens) }),
    ),
    http.get(route + '/live', async () => {
      reads++
      await first
      return HttpResponse.json(
        finish ? { ...room, phase: 'finished', revision: 6 } : room,
      )
    }),
  )
  const abort = new AbortController()
  const states: Connection[] = []
  connect(id, (v) => states.push(v), abort.signal)
  try {
    await waitFor(() => expect(sockets.length).toBe(1))
    const { handlers, close } = sockets[0]
    handlers.get('Ready')?.(event)
    await waitFor(() => expect(reads).toBe(1))
    handlers.get('Progress')?.({ ...event, answered: 2, total: 3 })
    unlock()
    await waitFor(() => expect(states.at(-1)?.room?.progress?.answered).toBe(2))
    handlers.get('Progress')?.({ ...event, answered: 3, total: 3 })
    expect(states.at(-1)?.room?.progress?.answered).toBe(3)
    expect(reads).toBe(1)
    for (let i = 0; i < 8; i++) handlers.get('Changed')?.(event)
    await waitFor(() => expect(reads).toBe(3))
    finish = true
    close()
    await waitFor(() => expect(states.at(-1)?.room?.phase).toBe('finished'))
    expect(tokens).toBe(1)
    expect(reads).toBe(4)
  } finally {
    abort.abort()
  }
})
test('відновлення після розриву перевіряє стан і бере новий дозвіл', async () => {
  let tokens = 0,
    reads = 0
  server.use(
    http.post(route + '/live-token', () =>
      HttpResponse.json({ accessToken: String(++tokens) }),
    ),
    http.get(route + '/live', () => {
      reads++
      return HttpResponse.json(room)
    }),
  )
  const abort = new AbortController()
  const states: Connection[] = []
  connect(id, (v) => states.push(v), abort.signal)
  try {
    await waitFor(() => expect(sockets).toHaveLength(1))
    sockets[0].handlers.get('Ready')?.(event)
    await waitFor(() => expect(states.at(-1)?.status).toBe('ready'))
    sockets[0].close()
    await waitFor(() => expect(sockets).toHaveLength(2))
    expect(reads).toBe(2)
    expect(tokens).toBe(2)
    sockets[1].handlers.get('Ready')?.(event)
    await waitFor(() => expect(states.at(-1)?.status).toBe('ready'))
    expect(reads).toBe(3)
  } finally {
    abort.abort()
  }
  expect(sockets[1].stop).toHaveBeenCalledOnce()
})
test('повтор відповіді після втрати підтвердження зберігає requestId і ревізію', async () => {
  const writes: unknown[] = []
  server.use(
    http.post(route + '/answers', async ({ request }) => {
      writes.push(await request.json())
      return writes.length === 1
        ? HttpResponse.error()
        : HttpResponse.json({ accepted: true, revision: 5 })
    }),
  )
  const views: Draft[] = []
  const writer = answerWriter(room, (v) => views.push(v), vi.fn())
  try {
    writer.observe(room, true)
    writer.edit({ selected: [o] }, true)
    await waitFor(() => expect(views.at(-1)?.status).toBe('retry'))
    writer.observe({ ...room, revision: 6 }, true)
    expect(writes).toHaveLength(1)
    writer.observe(room, true)
    await waitFor(() => expect(views.at(-1)?.status).toBe('confirmed'))
    expect(writes[1]).toEqual(writes[0])
    expect(writes[0]).toMatchObject({
      round: 5,
      input: { revision: 0, confirm: true, questionId: q },
    })
  } finally {
    writer.dispose()
  }
})
test('анонімне опитування з малою участю не показує голоси за варіантами', () => {
  if (!room.question) throw Error()
  render(
    <HostQuestion
      room={{
        ...room,
        phase: 'review',
        question: { ...room.question, anonymous: true, type: 'poll' },
        distribution: { total: 3 },
      }}
    />,
  )
  expect(screen.getByText(/Учасників опитування — 3/)).toBeVisible()
  expect(screen.queryByLabelText(/Голосів/)).not.toBeInTheDocument()
})
test.each([true, false])('видимість правильності для гравця %s', (reveal) => {
  const personal = {
    points: 100,
    maximum: 200,
    place: 1,
    podium: true,
    correct: true,
  }
  const board = [{ place: 1, name: 'Леся', points: 100, avatar: [] }]
  const view = (ranking: boolean) => (
    <MemoryRouter>
      <LiveResults
        room={{
          ...room,
          phase: 'review',
          host: false,
          board: ranking && !reveal ? board : null,
          personal: reveal ? personal : null,
        }}
      />
    </MemoryRouter>
  )
  const { rerender } = render(view(true))
  expect(!!screen.queryByText('Правильно!')).toBe(reveal)
  expect(!!screen.queryByText('Леся')).toBe(!reveal)
  rerender(view(false))
  expect(screen.queryByText('Леся')).not.toBeInTheDocument()
  expect(!!screen.queryByText(/Чекаємо на наступне/)).toBe(!reveal)
  expect(!!screen.queryByText(/Ти на п’єдесталі/)).toBe(reveal)
})
