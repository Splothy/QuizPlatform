import { useState, useEffect, useEffectEvent } from 'react'
import { useQuery, useMutation } from '@tanstack/react-query'
import { z } from 'zod'
import { post } from '../../shared/api/httpClient'
import RequestError from '../../shared/components/RequestError'
import { useAccount } from '../account/useAccount'
import {
  libraryError,
  previewQuery,
  quizPath,
  type PreviewData,
} from '../library/libraryApi'
import { ImageThumb } from '../library/LibraryCommon'
import { move } from './quizSchema'
import { MoveButtons } from './QuestionFields'

const score = z.object({
  correct: z.boolean().nullable(),
  points: z.int(),
  maximum: z.int(),
})
type Item = PreviewData['questions'][number]
type Props = {
  id: string
  revision: number
  questionId?: string
  jump: (field: string) => void
  onConflict: () => void
}

export function Issues({
  errors,
  jump,
}: {
  errors: PreviewData['errors']
  jump: (field: string) => void
}) {
  return (
    <div className="editor-issues">
      {Object.entries(errors).map(([key, messages]) => {
        const index = /^questions\[(\d+)\]/.exec(key)?.[1]
        return (
          <button key={key} onClick={() => jump(key)}>
            {index !== undefined
              ? 'Запитання ' + (Number(index) + 1) + '. '
              : ''}
            {messages.join(' ')}
          </button>
        )
      })}
    </div>
  )
}

export default function Preview({
  id,
  revision,
  questionId,
  jump,
  onConflict,
}: Props) {
  const { user } = useAccount()
  const query = useQuery(previewQuery(user.id, id, questionId))
  const [index, setIndex] = useState(0)
  const [finished, setFinished] = useState(false)
  if (query.isError)
    return (
      <RequestError error={query.error} onRetry={() => void query.refetch()} />
    )
  if (!query.data) return <p role="status">Завантаження…</p>
  const data = query.data
  if (data.revision !== revision)
    return (
      <button className="button secondary" onClick={onConflict}>
        Чернетка змінилася. Вибрати версію
      </button>
    )
  const q = data.questions[index]
  return (
    <>
      <p>
        Готово {data.ready} з {data.total} · Максимум {data.maxPoints} балів
      </p>
      {!!data.skipped.length && (
        <p>Пропущено незавершені запитання № {data.skipped.join(', ')}.</p>
      )}
      {q && !questionId && data.totalSeconds > 0 && (
        <Countdown
          seconds={data.totalSeconds}
          label="Весь квіз"
          expire={() => setFinished(true)}
        />
      )}
      {finished ? (
        <p role="status">
          Час квізу вичерпано. Відкрий перегляд ще раз, щоб почати спочатку.
        </p>
      ) : (
        q && (
          <>
            <CheckAnswer key={q.id} id={id} q={q} revision={revision} />
            {data.ready > 1 && (
              <div className="shelf-main">
                <button
                  className="button secondary"
                  disabled={!index}
                  onClick={() => setIndex(index - 1)}
                >
                  Назад
                </button>
                <strong>
                  {index + 1} / {data.ready}
                </strong>
                <button
                  className="button primary"
                  disabled={index + 1 === data.ready}
                  onClick={() => setIndex(index + 1)}
                >
                  Далі
                </button>
              </div>
            )}
          </>
        )
      )}
      {(!questionId || !q) && <Issues errors={data.errors} jump={jump} />}
    </>
  )
}

function Countdown({
  seconds,
  label,
  expire,
}: {
  seconds: number
  label: string
  expire: () => void
}) {
  const [left, setLeft] = useState(seconds)
  const finish = useEffectEvent(expire)
  useEffect(() => {
    const end = performance.now() + seconds * 1000
    const timer = window.setInterval(() => {
      const value = Math.max(0, Math.ceil((end - performance.now()) / 1000))
      setLeft(value)
      if (!value) {
        window.clearInterval(timer)
        finish()
      }
    }, 250)
    return () => window.clearInterval(timer)
  }, [seconds])
  return (
    <strong role="timer">
      {label} · {left} с
    </strong>
  )
}

function CheckAnswer({
  q,
  id,
  revision,
}: {
  q: Item
  id: string
  revision: number
}) {
  const options = q.options ?? []
  const [order, setOrder] = useState(options)
  const [selected, setSelected] = useState<string[]>([])
  const [text, setText] = useState('')
  const [matches, setMatches] = useState<Record<string, string>>({})
  const [game, setGame] = useState(false)
  const [start, setStart] = useState(() => performance.now())
  const [timeout, setTimeoutReached] = useState(false)
  const check = useMutation({
    gcTime: 0,
    mutationFn: async (expired: boolean) => {
      const answer =
        q.type === 'text'
          ? { text }
          : q.type === 'matching'
            ? { matches }
            : q.type === 'order'
              ? { selected: order.map((o) => o.id) }
              : { selected }
      return score.parse(
        await post(quizPath(id) + '/preview/answer', {
          revision,
          questionId: q.id,
          answer,
          elapsedMs: expired
            ? q.seconds * 1000
            : Math.round(performance.now() - start),
          game,
        }),
      )
    },
  })
  const multiple =
    q.type === 'multiple' || (q.type === 'poll' && !q.singleChoice)
  return (
    <div className="dialog-form">
      <h3>
        {q.number}. {q.text}
      </h3>
      {q.image && <ImageThumb id={q.image.assetId} alt={q.image.alt ?? ''} />}
      <p>
        {q.seconds && !check.data && !timeout ? (
          <Countdown
            label="На відповідь"
            seconds={q.seconds}
            expire={() => {
              if (check.isPending) return
              setTimeoutReached(true)
              if (q.type !== 'poll' || selected.length) check.mutate(true)
            }}
          />
        ) : q.seconds ? (
          q.seconds + ' с'
        ) : (
          'Без таймера'
        )}{' '}
        ·{' '}
        {q.points
          ? q.points + ' балів'
          : q.anonymous
            ? 'Анонімне опитування'
            : 'Опитування'}
      </p>
      <fieldset
        className="dialog-form"
        disabled={timeout || !!check.data || check.isPending}
      >
        {q.seconds > 0 && q.points > 0 && (
          <label>
            <input
              type="checkbox"
              checked={game}
              onChange={(e) => setGame(e.target.checked)}
            />{' '}
            Врахувати швидкість
          </label>
        )}
        {q.type === 'text' && (
          <label className="auth-field">
            Твоя відповідь
            <input
              maxLength={512}
              value={text}
              onChange={(e) => setText(e.target.value)}
            />
          </label>
        )}
        {q.type === 'order' && <p>Розташуй у правильному порядку.</p>}
        {order.map((o, i) => {
          const content = (
            <>
              {o.image && (
                <ImageThumb id={o.image.assetId} alt={o.image.alt ?? ''} />
              )}
              <span>{o.text}</span>
            </>
          )
          if (q.type === 'order')
            return (
              <div key={o.id} className="preview-option">
                {content}
                <MoveButtons
                  count={order.length}
                  index={i}
                  label={'варіант ' + (i + 1)}
                  onMove={(to) => setOrder(move(order, i, to))}
                />
              </div>
            )
          if (q.matches)
            return (
              <label key={o.id} className="auth-field">
                {content}
                <select
                  value={matches[o.id] ?? ''}
                  onChange={(e) => {
                    const next = { ...matches }
                    if (e.target.value) next[o.id] = e.target.value
                    else delete next[o.id]
                    setMatches(next)
                  }}
                >
                  <option value="">Вибери пару</option>
                  {q.matches.map((m) => (
                    <option
                      key={m}
                      value={m}
                      disabled={
                        Object.values(matches).includes(m) &&
                        matches[o.id] !== m
                      }
                    >
                      {m}
                    </option>
                  ))}
                </select>
              </label>
            )
          return (
            <label className="preview-option" key={o.id}>
              <input
                name="preview-choice"
                type={multiple ? 'checkbox' : 'radio'}
                checked={selected.includes(o.id)}
                onChange={(e) =>
                  setSelected(
                    !multiple
                      ? [o.id]
                      : e.target.checked
                        ? [...selected, o.id]
                        : selected.filter((id) => id !== o.id),
                  )
                }
              />
              {content}
            </label>
          )
        })}
        {!check.data && (
          <button
            className="button primary"
            disabled={q.type === 'poll' && !selected.length}
            onClick={() => check.mutate(false)}
          >
            Перевірити відповідь
          </button>
        )}
      </fieldset>
      {timeout && <p>Час запитання вичерпано.</p>}
      {timeout && !check.data && !check.isPending && (
        <button
          className="auth-text"
          onClick={() => {
            setTimeoutReached(false)
            check.reset()
            setStart(performance.now())
          }}
        >
          Повторити запитання
        </button>
      )}
      {check.error && <p role="alert">{libraryError(check.error)}</p>}
      {check.data && (
        <>
          <strong role="status">
            {check.data.correct === null
              ? 'Голос прийнято в перегляді'
              : (check.data.correct
                  ? 'Правильно'
                  : check.data.points
                    ? 'Частково правильно'
                    : 'Неправильно') +
                ' · ' +
                check.data.points +
                ' з ' +
                check.data.maximum +
                ' балів'}
          </strong>
          <button
            className="auth-text"
            onClick={() => {
              setTimeoutReached(false)
              check.reset()
              setStart(performance.now())
            }}
          >
            Спробувати ще раз
          </button>
        </>
      )}
    </div>
  )
}
