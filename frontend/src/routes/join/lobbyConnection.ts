import {
  HubConnectionBuilder,
  HttpTransportType,
  LogLevel,
} from '@microsoft/signalr'
import { z } from 'zod'
import { HttpError, request } from '../../shared/api/httpClient'
import {
  event,
  lobbyChange,
  progressChange,
  readRoom,
  over,
  path,
  type Room,
  type LobbyChange,
  type ProgressChange,
} from './liveApi'

declare const __LIVE_ORIGIN__: string
type Lobby = {
  phase: string
  runId: string
  revision: number
  lobby?: Room['lobby']
}
export function mergeLobby<T extends Lobby>(room: T, delta: LobbyChange): T {
  if (
    room.phase !== 'lobby' ||
    room.runId !== delta.runId ||
    room.revision !== delta.revision
  )
    return room
  const seats = new Map(room.lobby?.map((s) => [s.id, s]))
  for (const s of delta.updated) seats.set(s.id, s)
  for (const id of delta.removed) seats.delete(id)
  return { ...room, lobby: Array.from(seats.values()) }
}
export function mergeProgress(room: Room, delta: ProgressChange) {
  if (
    !room.host ||
    room.phase !== 'question' ||
    room.runId !== delta.runId ||
    room.revision !== delta.revision
  )
    return room
  return { ...room, progress: { answered: delta.answered, total: delta.total } }
}
function socket(token: string) {
  return new HubConnectionBuilder()
    .withUrl(__LIVE_ORIGIN__ + '/hubs/live', {
      transport: HttpTransportType.WebSockets,
      skipNegotiation: true,
      withCredentials: false,
      accessTokenFactory: () => token,
    })
    .configureLogging(LogLevel.None)
    .build()
}
export type Connection = {
  room?: Room
  status: 'opening' | 'ready' | 'recovering' | 'denied' | 'error'
}
export function connect(
  id: string,
  update: (view: Connection) => void,
  signal: AbortSignal,
) {
  let room: Room | undefined
  let hub: ReturnType<typeof socket> | undefined
  let reading = false,
    again = false,
    stopped = false,
    ready = false,
    starting = false
  let failures = 0
  let timer: number | undefined, watchdog: number | undefined
  let queued: (LobbyChange | ProgressChange)[] = []
  function publish(status: Connection['status']) {
    if (!stopped)
      update({ room: status === 'denied' ? undefined : room, status })
  }
  function disconnect() {
    window.clearTimeout(watchdog)
    ready = false
    const old = hub
    hub = undefined
    if (old) void old.stop().catch(() => undefined)
  }
  function stop() {
    stopped = true
    window.clearTimeout(timer)
    disconnect()
    queued = []
    window.removeEventListener('online', online)
    document.removeEventListener('visibilitychange', resume)
    signal.removeEventListener('abort', stop)
  }
  function retry(error?: unknown) {
    if (stopped) return
    if (
      error instanceof HttpError &&
      [401, 403, 404, 410].includes(error.status)
    ) {
      publish('denied')
      stop()
      return
    }
    if (error instanceof z.ZodError) {
      publish('error')
      stop()
      return
    }
    publish('recovering')
    const wait = error instanceof HttpError ? Number(error.retryAfter) : 0
    window.clearTimeout(timer)
    timer = window.setTimeout(
      refresh,
      wait > 0
        ? wait * 1000
        : Math.min(8000, 350 * 2 ** Math.min(failures++, 5)) +
            Math.random() * 250,
    )
  }
  function online() {
    if (!ready || failures) refresh()
  }
  function resume() {
    if (document.visibilityState === 'visible' && !reading) refresh()
  }
  function patch(current: Room, delta: LobbyChange | ProgressChange) {
    return 'updated' in delta
      ? mergeLobby(current, delta)
      : mergeProgress(current, delta)
  }
  function delta(value: LobbyChange | ProgressChange | undefined) {
    if (
      !value ||
      value.runId !== id ||
      stopped ||
      value.revision < (room?.revision ?? 0)
    )
      return
    if (reading || !room || !ready) {
      queued.push(value)
      return
    }
    if (value.revision > room.revision) {
      refresh()
      return
    }
    const next = patch(room, value)
    if (next !== room) {
      room = next
      publish('ready')
    }
  }
  // Only one read at a time. Changes during a read trigger a single follow-up read.
  function refresh() {
    if (stopped) return
    window.clearTimeout(timer)
    if (reading) {
      again = true
      return
    }
    reading = true
    void readRoom(id, AbortSignal.any([signal, AbortSignal.timeout(15000)]))
      .then((next) => {
        if (stopped) return
        if (next.revision >= (room?.revision ?? 0)) {
          room = queued.reduce(patch, next)
          if (queued.some((d) => d.revision > next.revision)) again = true
        }
        queued = []
        if (room && over(room)) {
          publish('ready')
          stop()
          return
        }
        if (ready) {
          failures = 0
          publish('ready')
        } else if (!hub && !starting && !again) void open()
      })
      .catch((error) => {
        again = false
        queued = []
        retry(error)
      })
      .finally(() => {
        reading = false
        if (again) {
          again = false
          refresh()
        }
      })
  }
  async function open() {
    if (stopped || starting || hub) return
    starting = true
    try {
      const raw = await request(path(id) + '/live-token', {
        method: 'POST',
        signal: AbortSignal.any([signal, AbortSignal.timeout(10000)]),
      })
      if (stopped) return
      const current = socket(
        z.object({ accessToken: z.string().min(1) }).parse(raw).accessToken,
      )
      hub = current
      current.on('Ready', (raw: unknown) => {
        if (hub !== current || event.safeParse(raw).data?.runId !== id) return
        window.clearTimeout(watchdog)
        ready = true
        refresh()
      })
      current.on('Changed', (raw: unknown) => {
        const e = event.safeParse(raw).data
        if (
          hub !== current ||
          e?.runId !== id ||
          e.revision < (room?.revision ?? 0)
        )
          return
        queued = queued.filter((d) => 'updated' in d)
        refresh()
      })
      current.on('Lobby', (raw: unknown) => {
        if (hub === current) delta(lobbyChange.safeParse(raw).data)
      })
      current.on('Progress', (raw: unknown) => {
        if (hub === current) delta(progressChange.safeParse(raw).data)
      })
      current.onclose(() => {
        if (hub !== current || stopped) return
        const connected = ready
        disconnect()
        publish('recovering')
        // A final Changed can race the WebSocket close. Read HTTP before reconnecting.
        if (connected) {
          if (!reading) refresh()
        } else retry()
      })
      watchdog = window.setTimeout(() => {
        if (hub === current && !ready) {
          disconnect()
          retry()
        }
      }, 12000)
      await current.start()
    } catch (error) {
      disconnect()
      if (error instanceof HttpError && error.status === 409 && !failures) {
        failures++
        refresh()
      } else retry(error)
    } finally {
      starting = false
    }
  }
  signal.addEventListener('abort', stop, { once: true })
  window.addEventListener('online', online)
  document.addEventListener('visibilitychange', resume)
  void open()
  return refresh
}
