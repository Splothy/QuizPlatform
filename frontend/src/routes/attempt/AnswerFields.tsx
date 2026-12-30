import { useEffect, useState } from 'react'
import { headers, type Auth, type Answer, type Question } from './attemptApi'
import Icon from '../../shared/components/Icon'

function AttemptPicture({
  image,
  auth,
}: {
  image: NonNullable<Question['image']>
  auth: Auth
}) {
  const [url, setUrl] = useState<string>()
  const { id, epoch, tabId } = auth
  useEffect(() => {
    const abort = new AbortController()
    let objectUrl: string | undefined
    async function load() {
      const response = await fetch(
        '/api/attempts/' + id + '/media/' + image.assetId,
        {
          headers: headers({ id, epoch, tabId }),
          signal: abort.signal,
          redirect: 'error',
        },
      )
      if (!response.ok) throw Error()
      const file = await response.blob()
      if (abort.signal.aborted) return
      objectUrl = URL.createObjectURL(file)
      setUrl(objectUrl)
    }
    void load().catch(() => {
      if (!abort.signal.aborted) setUrl('')
    })
    return () => {
      abort.abort()
      if (objectUrl) URL.revokeObjectURL(objectUrl)
    }
  }, [id, tabId, epoch, image.assetId])
  return url ? (
    <img src={url} alt={image.alt ?? ''} />
  ) : (
    <span>
      {url === '' ? image.alt || 'Зображення недоступне' : 'Завантаження…'}
    </span>
  )
}
function Picture({
  image,
  auth,
}: {
  image: NonNullable<Question['image']>
  auth: Auth | string
}) {
  return typeof auth === 'string' ? (
    <img
      src={'/api/runs/' + auth + '/live/media/' + image.assetId}
      alt={image.alt ?? ''}
    />
  ) : (
    <AttemptPicture auth={auth} image={image} />
  )
}
type Props = {
  question: Question
  auth: Auth | string
  value: Answer
  free: boolean
  edit: (value: Answer, confirm?: boolean) => void
}
const instructions = {
  single: 'Обери один варіант',
  boolean: 'Правда чи неправда?',
  multiple: 'Обери один або кілька варіантів',
  text: 'Введи відповідь',
  matching: 'Знайди пари',
  order: 'Натискай у правильному порядку',
  poll: 'Опитування',
}
export default function AnswerFields({
  question: q,
  auth,
  value,
  free,
  edit,
}: Props) {
  const { type, options } = q
  const selected = value.selected ?? []
  const pairs = value.matches ?? {}
  const poll = type === 'poll'
  const instant =
    type === 'single' ||
    type === 'boolean' ||
    (poll && q.singleChoice && !(free && q.anonymous))
  const one =
    type === 'single' || type === 'boolean' || (poll && q.singleChoice)
  const order = type === 'order'
  const valid =
    type === 'text'
      ? !!value.text?.trim()
      : type === 'matching'
        ? Object.keys(pairs).length > 0
        : selected.length > 0
  function choose(id: string) {
    const updated = one
      ? [id]
      : selected.includes(id)
        ? selected.filter((v) => v !== id)
        : [...selected, id]
    edit(updated.length ? { selected: updated } : {}, instant)
  }
  function pair(id: string, match: string) {
    const next = { ...pairs }
    if (match) next[id] = match
    else delete next[id]
    edit(Object.keys(next).length ? { matches: next } : {})
  }
  return (
    <>
      <div className="attempt-meta">
        <span>
          {poll
            ? q.anonymous
              ? 'Анонімне опитування'
              : 'Опитування'
            : instructions[type]}
        </span>
        {!poll && typeof auth !== 'string' && <span>{q.points} балів</span>}
      </div>
      <h1 tabIndex={-1} ref={focusQuestion}>
        {q.text || instructions[type]}
      </h1>
      {q.image && (
        <div className="question-picture">
          <Picture image={q.image} auth={auth} />
        </div>
      )}
      {poll && (
        <p>
          {q.confirmed
            ? 'Голос зараховано. Змінити його вже не можна.'
            : (one ? 'Один варіант. ' : 'Можна обрати кілька. ') +
              (instant
                ? 'Вибір одразу зарахується.'
                : 'Голос зарахується після підтвердження.')}
        </p>
      )}
      {type === 'text' ? (
        <label className="auth-field">
          Твоя відповідь
          <textarea
            maxLength={512}
            rows={3}
            value={value.text ?? ''}
            onChange={(e) =>
              edit(e.target.value.trim() ? { text: e.target.value } : {})
            }
          />
        </label>
      ) : (
        <div className={type === 'matching' ? 'pair-list' : 'choice-list'}>
          {options.map((o, i) => {
            const content = (
              <>
                {o.image && <Picture image={o.image} auth={auth} />}
                {o.text || (!o.image ? 'Варіант ' + (i + 1) : null)}
              </>
            )
            if (type === 'matching')
              return (
                <label className="pair" key={o.id}>
                  <span>{content}</span>
                  <select
                    value={pairs[o.id] ?? ''}
                    onChange={(e) => pair(o.id, e.target.value)}
                  >
                    <option value="">Обери пару</option>
                    {q.matches.map((m) => (
                      <option
                        key={m}
                        value={m}
                        disabled={
                          pairs[o.id] !== m && Object.values(pairs).includes(m)
                        }
                      >
                        {m}
                      </option>
                    ))}
                  </select>
                </label>
              )
            const active = selected.includes(o.id)
            return (
              <button
                type="button"
                key={o.id}
                aria-pressed={active}
                onClick={() => choose(o.id)}
                className="attempt-choice"
              >
                <span className="choice-mark" aria-hidden={!order}>
                  {order ? (
                    active ? (
                      selected.indexOf(o.id) + 1
                    ) : (
                      '–'
                    )
                  ) : active ? (
                    <Icon name="check" />
                  ) : (
                    'АБВГДЕ'[i]
                  )}
                </span>
                <span>{content}</span>
              </button>
            )
          })}
        </div>
      )}
      {order && (
        <p>
          Вибрано {selected.length} з {options.length}. Повторне натискання
          скасовує вибір.
        </p>
      )}
      {!instant && (!free || poll) && !q.confirmed && (
        <button
          type="button"
          className="button primary confirm-answer"
          disabled={!valid}
          onClick={() => edit(value, true)}
        >
          {poll ? 'Підтвердити голос' : 'Підтвердити відповідь'}
        </button>
      )}
    </>
  )
}

function focusQuestion(node: HTMLHeadingElement | null) {
  node?.focus({ preventScroll: true })
}
