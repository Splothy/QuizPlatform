import { useEffect, useState } from 'react'
import {
  queryOptions,
  useQuery,
  useMutation,
  useQueryClient,
} from '@tanstack/react-query'
import { get, HttpError } from '../../shared/api/httpClient'
import Dialog from '../../shared/components/Dialog'
import { roster, path, control, type Room, type Action } from './liveApi'
import { Invitation } from './Lobby'

type Send = (action: Action) => void
const playersQuery = (id: string) =>
  queryOptions({
    queryKey: ['live-roster', id],
    gcTime: 0,
    staleTime: 0,
    retry: false,
    queryFn: async ({ signal }) =>
      roster.parse(await get(path(id) + '/players', signal)),
  })
function Players({
  id,
  send,
  busy,
}: {
  id: string
  send: Send
  busy: boolean
}) {
  const query = useQuery(playersQuery(id))
  const [selected, setSelected] = useState<{
    id: string
    name: string
    block: boolean
  }>()
  if (query.isPending) return <p role="status">Завантаження гравців…</p>
  if (query.isError)
    return (
      <button className="button secondary" onClick={() => void query.refetch()}>
        Повторити запит
      </button>
    )
  if (selected)
    return (
      <div className="dialog-form">
        <p>
          {selected.block ? 'Заблокувати' : 'Видалити'} гравця «{selected.name}
          »?{' '}
          {selected.block
            ? 'Повернення можливе лише після розблокування.'
            : 'Гравець зможе повернутися за запрошенням.'}
        </p>
        <button
          className="button primary"
          disabled={busy}
          onClick={() => {
            send({
              name: selected.block ? 'block' : 'remove',
              seatId: selected.id,
            })
            setSelected(undefined)
          }}
        >
          Підтвердити
        </button>
        <button
          className="button secondary"
          onClick={() => setSelected(undefined)}
        >
          Скасувати
        </button>
      </div>
    )
  return (
    <div className="dialog-form">
      <button
        className="button secondary"
        onClick={() => void query.refetch()}
        disabled={query.isFetching}
      >
        Оновити список
      </button>
      {query.data.length === 0 && <p>Гравців ще немає.</p>}
      {query.data.map((p) => (
        <div className="live-row" key={p.id}>
          <strong>{p.name}</strong>{' '}
          {p.blocked
            ? 'Заблоковано'
            : p.removed
              ? 'Видалено'
              : p.online
                ? 'У грі'
                : 'Без зв’язку'}
          {p.blocked ? (
            <button
              className="button secondary"
              disabled={busy}
              onClick={() => send({ name: 'unblock', seatId: p.id })}
            >
              Розблокувати
            </button>
          ) : (
            <>
              {!p.removed && (
                <button
                  className="button secondary"
                  disabled={busy}
                  onClick={() => setSelected({ ...p, block: false })}
                >
                  Видалити
                </button>
              )}
              <button
                className="button secondary"
                disabled={busy}
                onClick={() => setSelected({ ...p, block: true })}
              >
                Заблокувати
              </button>
            </>
          )}
        </div>
      ))}
    </div>
  )
}

export default function HostControls({
  room,
  sync,
  disabled,
}: {
  room: Room
  sync: () => void
  disabled: boolean
}) {
  const [dialog, setDialog] = useState<'access' | 'players' | 'close'>()
  const [pending, setPending] = useState<number>()
  const client = useQueryClient()
  const { question, phase, invitation } = room
  // The first name can arrive before its socket is ready. Read the roster only on demand.
  const change = useMutation({
    gcTime: 0,
    retry: false,
    networkMode: 'always',
    mutationFn: async (action: Action) => {
      if (action.name === 'start') {
        const players = await client.fetchQuery(playersQuery(room.runId))
        if (!players.some((p) => p.online && !p.removed && !p.blocked))
          return null
      }
      return control(room, action)
    },
    onSuccess: async (result, action) => {
      if (!result) return
      if ('confirmationRequired' in result) {
        setPending(result.unanswered)
        setDialog('close')
        return
      }
      if (
        action.name === 'remove' ||
        action.name === 'block' ||
        action.name === 'unblock'
      )
        await client.invalidateQueries({
          queryKey: ['live-roster', room.runId],
        })
    },
    onError: () => sync(),
  })
  // Changed normally arrives first. Only request a fallback snapshot if the event was missed.
  const action = change.variables
  useEffect(() => {
    if (
      !change.data ||
      !('accepted' in change.data) ||
      !action ||
      'seatId' in action
    )
      return
    if (action.name === 'late-join' && room.lateJoin === action.enabled) return
    if (action.name === 'rotate' && action.previous !== invitation?.key) return
    const timer = window.setTimeout(sync, 900)
    return () => window.clearTimeout(timer)
  }, [change.data, action, sync, room.lateJoin, invitation?.key])
  const busy = disabled || change.isPending
  const send: Send = (action) => {
    if (!busy) change.mutate(action)
  }
  const error = change.error && (
    <p role="alert">
      {change.error instanceof HttpError && change.error.status === 409
        ? 'Стан гри змінився. Перевір підключення гравців і поточне запитання.'
        : 'Не отримали підтвердження. Перевір актуальний стан гри.'}
    </p>
  )
  function dismiss() {
    if (!change.isPending) {
      setDialog(undefined)
      change.reset()
    }
  }
  return (
    <div className="live-controls">
      <div className="live-row">
        <button
          className="button secondary"
          onClick={() => setDialog('access')}
        >
          Запрошення
        </button>
        <button
          className="button secondary"
          onClick={() => setDialog('players')}
        >
          Гравці
        </button>
        {phase === 'lobby' ? (
          <button
            className="button primary"
            disabled={busy || !room.lobby?.length}
            onClick={() => send({ name: 'start' })}
          >
            Почати гру
          </button>
        ) : phase === 'question' && question ? (
          <button
            className="button primary"
            disabled={busy}
            onClick={() =>
              send({
                name: 'close-question',
                questionId: question.id,
                confirm: false,
              })
            }
          >
            Завершити запитання
          </button>
        ) : (
          <button
            className="button primary"
            disabled={busy}
            onClick={() => send({ name: 'next' })}
          >
            Далі
          </button>
        )}
      </div>
      {!dialog && error}
      {change.isSuccess && change.data === null && (
        <p role="status">
          Гравці ще підключаються. Спробуй почати гру за кілька секунд.
        </p>
      )}
      {dialog && (
        <Dialog
          title={
            dialog === 'access'
              ? 'Запрошення'
              : dialog === 'players'
                ? 'Гравці'
                : 'Завершити запитання?'
          }
          onDismiss={dismiss}
        >
          <div className="dialog-form">
            {dialog === 'access' && invitation && (
              <>
                <Invitation invite={invitation} key={invitation.key} />
                <label className="toggle">
                  <input
                    type="checkbox"
                    checked={
                      change.isPending && action?.name === 'late-join'
                        ? action.enabled
                        : room.lateJoin
                    }
                    disabled={busy}
                    onChange={(e) =>
                      send({ name: 'late-join', enabled: e.target.checked })
                    }
                  />
                  Вхід після початку гри
                </label>
                <p>
                  Після заміни старий код і посилання перестануть діяти.
                  Підключені гравці залишаться у грі.
                </p>
                <button
                  className="button secondary"
                  disabled={busy}
                  onClick={() =>
                    send({ name: 'rotate', previous: invitation.key })
                  }
                >
                  Замінити код і посилання
                </button>
              </>
            )}
            {dialog === 'players' && (
              <Players id={room.runId} send={send} busy={busy} />
            )}
            {dialog === 'close' && question && (
              <>
                <p>
                  Ще не підтвердили відповідь — {pending}. Зарахуємо останні
                  збережені відповіді.
                </p>
                <button
                  className="button primary"
                  disabled={busy}
                  onClick={() =>
                    send({
                      name: 'close-question',
                      questionId: question.id,
                      confirm: true,
                    })
                  }
                >
                  Підтвердити завершення
                </button>
                <button className="button secondary" onClick={dismiss}>
                  Скасувати
                </button>
              </>
            )}
            {error}
          </div>
        </Dialog>
      )}
    </div>
  )
}
