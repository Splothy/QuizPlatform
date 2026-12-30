import { useEffect, useRef, useState, useCallback } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { z } from 'zod'
import { pageTitle } from '../../shared/brand'
import NotFoundPage from '../../shared/components/NotFoundPage'
import { display } from '../attempt/display'
import { connect, type Connection } from './lobbyConnection'
import { over, type Room } from './liveApi'
import Lobby from './Lobby'
import LiveAnswer from './LiveAnswer'
import HostControls from './HostControls'
import LiveResults from './LiveResults'
import HostQuestion from './HostQuestion'
import './join.css'
import '../attempt/attempt.css'
import './live.css'

function Clock({ end }: { end: number }) {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const interval = window.setInterval(() => {
      const at = Date.now()
      setNow(at)
      if (at >= end) window.clearInterval(interval)
    }, 500)
    return () => window.clearInterval(interval)
  }, [end])
  return (
    <b
      className={'live-clock' + (end - now <= 10000 ? ' urgent' : '')}
      role="timer"
    >
      {display(end - now)}
    </b>
  )
}
function Game({
  room,
  connected,
  sync,
}: {
  room: Room
  connected: boolean
  sync: () => void
}) {
  const client = useQueryClient()
  const done = over(room)
  const deadline =
    room.phase === 'question' && room.deadline
      ? Date.parse(room.deadline) - room.offset
      : null
  const [elapsed, setElapsed] = useState(false)
  useEffect(() => {
    if (!done || room.phase !== 'finished') return
    void client.invalidateQueries({ queryKey: ['attempts/mine'] })
  }, [client, done, room.phase])
  useEffect(() => {
    if (!deadline || done) return
    const left = Math.max(0, deadline - Date.now())
    const lock = window.setTimeout(() => setElapsed(true), left)
    // Fallback for a missed round change. Spread reads out when many phones share a timer.
    const check = window.setTimeout(sync, left + 1200 + Math.random() * 1500)
    return () => {
      window.clearTimeout(lock)
      window.clearTimeout(check)
    }
  }, [deadline, done, sync])
  const active = connected && !room.pausedAt && !elapsed
  return (
    <>
      {room.phase !== 'lobby' && !done && (
        <div className="live-head">
          <div className="attempt-progress">
            Запитання {room.position} з {room.total}
            <progress
              aria-label="Прогрес гри"
              value={room.position}
              max={room.total}
            />
          </div>
          {room.host && room.phase === 'question' && room.progress && (
            <strong className="live-counter">
              Відповіли {room.progress.answered} / {room.progress.total}
            </strong>
          )}
          {deadline != null && <Clock end={deadline} />}
        </div>
      )}
      {room.pausedAt && !done && (
        <div className="live-row live-pause" role="status">
          Гра на паузі. Чекаємо на повернення ведучого.
          <Clock end={Date.parse(room.pausedAt) + 300000 - room.offset} />
        </div>
      )}
      {room.phase === 'lobby' ? (
        <Lobby room={room} />
      ) : room.phase === 'question' && !room.host ? (
        <LiveAnswer room={room} active={active} sync={sync} />
      ) : room.host &&
        (room.phase === 'question' || room.phase === 'review') ? (
        <HostQuestion room={room} />
      ) : (
        <LiveResults room={room} />
      )}
      {room.host && !done && (
        <HostControls room={room} sync={sync} disabled={!active} />
      )}
    </>
  )
}
function Session({ id }: { id: string }) {
  const [view, setView] = useState<Connection>({ status: 'opening' })
  const [retry, setRetry] = useState(0)
  const refresh = useRef<(() => void) | null>(null)
  const sync = useCallback(() => refresh.current?.(), [])
  useEffect(() => {
    const controller = new AbortController()
    refresh.current = connect(id, setView, controller.signal)
    const leave = () => {
      controller.abort()
      setView({ status: 'denied' })
    }
    window.addEventListener('quiboo-signout', leave)
    return () => {
      controller.abort()
      refresh.current = null
      window.removeEventListener('quiboo-signout', leave)
    }
  }, [id, retry])
  const { room, status } = view
  return (
    <section className="live-stage">
      <title>{pageTitle(room?.title ?? 'Гра наживо')}</title>
      {status === 'opening' && <p role="status">Підключення до гри…</p>}
      {status === 'recovering' && (
        <p className="connection-error" role="status">
          Відновлюємо зв’язок із грою…
        </p>
      )}
      {status === 'denied' ? (
        <div role="alert" className="live-wait">
          <h1>Гра недоступна</h1>
          <p>
            Перевір запрошення або повернись із пристрою, на якому ти
            приєднався.
          </p>
          <Link className="button primary" to="/join">
            Ввести код
          </Link>
        </div>
      ) : status === 'error' ? (
        <div role="alert">
          Не вдалося прочитати стан гри.
          <button
            className="button secondary"
            onClick={() => {
              setView({ status: 'opening' })
              setRetry((v) => v + 1)
            }}
          >
            Повторити
          </button>
        </div>
      ) : (
        room && (
          <Game
            key={room.revision}
            room={room}
            connected={status === 'ready'}
            sync={sync}
          />
        )
      )}
    </section>
  )
}
export default function LivePage() {
  const { runId } = useParams()
  const id = z.guid().safeParse(runId).data
  return id ? (
    <Session key={id} id={id} />
  ) : (
    <NotFoundPage title="Гру не знайдено" />
  )
}
