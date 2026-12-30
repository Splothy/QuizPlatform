import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Link, useLocation, useNavigate } from 'react-router'
import { z } from 'zod'
import { get, post, HttpError } from '../../shared/api/httpClient'
import { sessionQuery } from '../../shared/api/accountApi'
import { rulesSchema } from '../../shared/api/publicationApi'
import { pageTitle } from '../../shared/brand'
import { invitation, invalidInvite } from './invite'
import Player from './Player'
import './join.css'
import StartAttempt from '../attempt/StartAttempt'

const assets = z.object({
  items: z.array(
    z.object({
      id: z.guid(),
      kind: z.string(),
      assetKey: z.string(),
      enabled: z.boolean(),
      name: z.string(),
    }),
  ),
})
const selfEntry = rulesSchema.extend({
  runId: z.guid(),
  key: z.guid(),
  title: z.string(),
  description: z.string(),
  maxPoints: z.number(),
  closesAt: z.string(),
  timers: z.array(z.int()).nullable(),
  totalSeconds: z.int(),
})
const entry = z.union([
  z.object({ live: z.literal(true), runId: z.guid(), seatId: z.guid() }),
  selfEntry,
])
function message(error: Error) {
  if (error instanceof HttpError) {
    switch (error.status) {
      case 401:
        return 'Ця гра доступна лише після входу в акаунт.'
      case 403:
        return 'Доступ до цієї гри обмежено.'
      case 404:
        return 'Запрошення не знайдено. Гру закрито або ведучий змінив код і посилання.'
      case 409:
        switch (error.problem.title) {
          case 'Host cannot join as a player.':
            return 'Ти ведучий цієї гри. Спробуй інший код.'
          case 'Room is full.':
            return 'У лобі більше немає вільних місць.'
          case 'Joining is closed.':
            return 'Ведучий закрив вхід до гри.'
          default:
            return 'Стан гри змінився. Спробуй приєднатися ще раз.'
        }
      case 429:
        return 'Забагато спроб. Зачекай і повтори вхід.'
      case 400:
        return 'Перевір запрошення, ім’я та аватар.'
    }
  }
  return 'Не вдалося приєднатися. Перевір з’єднання та спробуй ще раз.'
}

function Rules({ data }: { data: z.infer<typeof selfEntry> }) {
  const time = data.durationSeconds
  const timers = new Set(data.timers)
  const reveal = {
    question: 'Після запитання',
    finish: 'Після проходження',
    closed: 'Після закриття доступу',
    never: 'Приховано',
  }
  return (
    <>
      <h1>{data.title}</h1>
      <p>{data.description}</p>
      <dl className="join-rules">
        <dt>Запитань</dt>
        <dd>{data.questionCount}</dd>
        <dt>Максимум балів</dt>
        <dd>{data.maxPoints}</dd>
        <dt>Залишилося спроб</dt>
        <dd>{data.remaining ?? 'Без обмежень'}</dd>
        <dt>
          {data.totalSeconds || !time ? 'Загальний час' : 'Сума таймерів'}
        </dt>
        <dd>
          {time
            ? [
                time >= 60 && Math.floor(time / 60) + ' хв',
                time % 60 && (time % 60) + ' с',
              ]
                .filter(Boolean)
                .join(' ')
            : 'Без загального ліміту'}
        </dd>
        {data.timers?.some((t) => t > 0) && (
          <>
            <dt>На запитання</dt>
            <dd>{timers.size === 1 ? data.timers[0] + ' с' : 'Різний час'}</dd>
          </>
        )}
        <dt>Навігація</dt>
        <dd>{data.rules.free ? 'Вільна' : 'Послідовна'}</dd>
        <dt>Бонус за швидкість</dt>
        <dd>{data.rules.game ? 'Так' : 'Ні'}</dd>
        <dt>Правильні відповіді</dt>
        <dd>{reveal[data.rules.reveal]}</dd>
        <dt>Доступ до</dt>
        <dd>{new Date(data.closesAt).toLocaleString('uk-UA')}</dd>
      </dl>
      <p role="status">
        {data.active
          ? data.active.sameDevice
            ? 'Є незавершена спроба на цьому пристрої.'
            : 'Продовжити можна лише на пристрої, де ти почав гру.'
          : data.votingClosed
            ? 'Голосування завершено.'
            : data.remaining === 0
              ? 'Спроби вичерпано.'
              : 'Запрошення дійсне. Спробу ще не розпочато.'}
      </p>
    </>
  )
}

function JoinForm({ token, nickname }: { token: string; nickname: string }) {
  const navigate = useNavigate()
  const [cap, setCap] = useState(false)
  const [value, setValue] = useState(token)
  const [invalid, setInvalid] = useState(false)
  const catalog = useQuery({
    queryKey: ['avatars', 'available'],
    queryFn: async ({ signal }) =>
      assets
        .parse(await get('/avatars?pageSize=100', signal))
        .items.filter((item) => item.enabled),
    staleTime: 60000,
  })
  const player = catalog.data?.find(
    (a) => a.kind === 'character' && a.assetKey === 'player',
  )
  const hat = catalog.data?.find(
    (a) => a.kind === 'clothing' && a.assetKey === 'cap',
  )
  const join = useMutation({
    gcTime: 0,
    onSuccess: (data) => {
      if ('live' in data)
        void navigate('/live/' + data.runId, { replace: true })
    },
    mutationFn: async (body: {
      code?: string
      key?: string
      name: string
      avatar: string[]
    }) => entry.parse(await post('/runs/join', body)),
  })
  if (join.data)
    return (
      <>
        {'live' in join.data ? (
          <p role="status">Відкриваємо гру…</p>
        ) : (
          <>
            <Rules data={join.data} />
            <StartAttempt data={join.data} name={join.variables.name} />
          </>
        )}
        <Link
          to="/join"
          onClick={() => {
            join.reset()
            setValue('')
          }}
          className="button secondary"
        >
          Інша гра
        </Link>
      </>
    )
  const secret = invitation(value)?.key
  return (
    <>
      <h1>Приєднатись до гри</h1>
      <form
        className="dialog-form"
        onSubmit={(e) => {
          e.preventDefault()
          const invite = invitation(value)
          if (!invite) {
            setInvalid(true)
            return
          }
          if (join.isPending) return
          const name = String(new FormData(e.currentTarget).get('name')).trim()
          const avatar = [
            ...(player ? [player.id] : []),
            ...(cap && hat ? [hat.id] : []),
          ]
          join.mutate({ ...invite, name, avatar })
        }}
      >
        {secret ? (
          <div className="join-key">
            <strong>Запрошення за посиланням</strong>
            <button
              type="button"
              onClick={() => {
                setValue('')
                join.reset()
              }}
              disabled={join.isPending}
            >
              Змінити
            </button>
          </div>
        ) : (
          <label className="auth-field">
            Код або посилання
            <input
              value={value}
              placeholder="002 031"
              required
              autoComplete="off"
              disabled={join.isPending}
              onChange={(e) => {
                setInvalid(false)
                setValue(e.target.value)
                join.reset()
              }}
            />
          </label>
        )}
        {invalid && <p role="alert">{invalidInvite}</p>}
        <div className="player-row">
          <Player cap={!!hat && cap} />
          <div className="dialog-form">
            <label className="auth-field">
              Ім’я у грі
              <input
                name="name"
                defaultValue={nickname.length <= 30 ? nickname : ''}
                placeholder="Гравець"
                maxLength={30}
                disabled={join.isPending}
              />
            </label>
            {hat && (
              <label className="toggle">
                <input
                  type="checkbox"
                  checked={cap}
                  onChange={(e) => setCap(e.target.checked)}
                  disabled={join.isPending}
                />
                {hat.name}
              </label>
            )}
          </div>
        </div>
        <p>Аватар відображається в іграх наживо.</p>
        {join.error && <p role="alert">{message(join.error)}</p>}
        {join.error instanceof HttpError && join.error.status === 401 && (
          <Link
            className="button secondary"
            to={
              '/login?redirectTo=/join#' +
              (join.variables?.key ?? join.variables?.code ?? '')
            }
          >
            Увійти й повернутися до гри
          </Link>
        )}
        <button className="button primary" disabled={join.isPending}>
          {join.isPending ? 'Приєднуємося…' : 'Приєднатися'}
        </button>
      </form>
    </>
  )
}

export default function JoinPage() {
  const session = useQuery({ ...sessionQuery, staleTime: 60_000 })
  const { hash } = useLocation()
  return (
    <section className="container join-page">
      <title>{pageTitle('Приєднання до гри')}</title>
      <div className="join-panel dialog-form">
        {session.isPending ? (
          <p role="status">Завантаження…</p>
        ) : (
          <JoinForm
            key={hash + ':' + (session.data?.id ?? 'guest')}
            token={hash.slice(1)}
            nickname={session.data?.nickname ?? ''}
          />
        )}
      </div>
      <Link to="/">На головну</Link>
    </section>
  )
}
