import Icon from '../../shared/components/Icon'
import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { z } from 'zod'
import { pageTitle } from '../../shared/brand'
import Dialog from '../../shared/components/Dialog'
import NotFoundPage from '../../shared/components/NotFoundPage'
import { tabId } from './attemptApi'
import { initial, connectAttempt, type State } from './session'
import AnswerFields from './AnswerFields'
import Timers from './Timers'
import './attempt.css'

function Review({ review }: { review: NonNullable<State['review']> }) {
  const {
    question,
    feedback: { key },
  } = review
  function label(id: string) {
    const index = question.options.findIndex((o) => o.id === id)
    const item = question.options[index]
    return item?.text || item?.image?.alt || 'Варіант ' + (index + 1)
  }
  const answers =
    key.accepted ??
    key.correct?.map(label) ??
    key.pairs?.map((pair) => label(pair.id) + ' — ' + pair.match) ??
    []
  return (
    <p className="answer-review" role="status">
      <strong>Правильна відповідь</strong>{' '}
      {key.order?.map(label).join(' → ') ?? answers.join(', ')}
    </p>
  )
}

const ScorePanel = lazy(() => import('../statistics/ScorePanel'))
function Finished({ id }: { id: string }) {
  const client = useQueryClient()
  useEffect(() => {
    void client.invalidateQueries({ queryKey: ['publication'] })
    void client.invalidateQueries({ queryKey: ['attempts/mine'] })
  }, [client])
  return (
    <>
      <h1>Тест завершено</h1>
      <Suspense fallback={<p>Отримуємо результат…</p>}>
        <ScorePanel id={id} />
      </Suspense>
    </>
  )
}
function Attempt({ id }: { id: string }) {
  const [state, setState] = useState(initial)
  const session = useRef<ReturnType<typeof connectAttempt> | null>(null)
  useEffect(() => {
    const current = connectAttempt(id, setState)
    session.current = current
    return () => {
      session.current = null
      current.disconnect()
    }
  }, [id])
  const { status, view, busy, notice, review, pending, skipped } = state
  const offline = status === 'offline'
  const q = view?.question
  const blocked = busy || offline || (!!pending && q?.type !== 'poll')
  const title =
    status === 'finished'
      ? 'Тест завершено'
      : view
        ? 'Запитання ' + view.position + ' з ' + view.total
        : 'Проходження квізу'
  const retry = (
    <button
      className="button secondary"
      onClick={() => session.current?.sync()}
    >
      Відновити зв’язок
    </button>
  )
  return (
    <section className="attempt">
      <title>{pageTitle(title)}</title>
      {status === 'opening' && <p role="status">Відкриваємо спробу…</p>}
      {status === 'locked' && (
        <div className="attempt-end">
          <h1>Тест відкрито в іншій вкладці</h1>
          <p>
            Після переходу попередня вкладка заблокується. Відлік часу
            триватиме.
          </p>
          <button
            className="button primary"
            disabled={busy}
            onClick={() => session.current?.takeover()}
          >
            Продовжити тут
          </button>
        </div>
      )}
      {status === 'unavailable' && <h1>Не вдалося відкрити тест</h1>}
      {status === 'finished' && <Finished id={id} />}
      {notice && <p role="status">{notice}</p>}
      {review && <Review review={review} />}
      {offline && (
        <div className="connection-error" role="alert">
          <p>
            {state.timedOut ? (
              'Час сплив. Після підключення перевіримо, що сервер встиг зарахувати.'
            ) : (
              <>
                {pending
                  ? 'Відповідь очікує на відправлення. '
                  : 'Немає зв’язку з сервером. '}
                Таймери тривають. Через 15 хвилин без зв’язку спроба
                завершиться.
              </>
            )}
          </p>
          {retry}
        </div>
      )}
      {view && q && (
        <>
          <header className="attempt-header">
            <div className="attempt-progress">
              <strong>{title}</strong>
              <progress
                max={view.total}
                value={
                  view.progress
                    ? view.progress.filter((p) => p.answered).length
                    : view.position
                }
                aria-label={view.free ? 'Відповіді' : 'Поточне запитання'}
              />
            </div>
            <Timers key={q.id} view={view} offline={offline} />
          </header>
          {view.progress && (
            <nav aria-label="Перехід між запитаннями" className="question-nav">
              {view.progress.map((p, i) => (
                <button
                  key={p.questionId}
                  aria-current={p.questionId === q.id ? 'step' : undefined}
                  className={p.answered ? 'answered' : ''}
                  aria-label={
                    'Запитання ' +
                    (i + 1) +
                    (p.answered ? ', є відповідь' : ', без відповіді')
                  }
                  disabled={blocked || p.questionId === q.id}
                  onClick={() => session.current?.navigate(p.questionId)}
                >
                  {i + 1}
                  {p.answered && <Icon name="check" />}
                </button>
              ))}
            </nav>
          )}
          <fieldset
            className="attempt-prompt"
            disabled={
              busy ||
              !!pending?.confirm ||
              q.confirmed ||
              !!skipped ||
              state.timedOut
            }
            key={q.id}
          >
            <AnswerFields
              question={q}
              auth={{ id, tabId: tabId(), epoch: view.epoch }}
              value={pending?.answer ?? q.answer ?? {}}
              free={view.free}
              edit={(answer, confirm) => session.current?.edit(answer, confirm)}
            />
          </fieldset>
          <div className="attempt-controls">
            <p role="status">
              {state.localError && pending
                ? 'Локальна копія недоступна. Не закривай вкладку.'
                : offline && pending
                  ? 'Очікує на з’єднання'
                  : pending
                    ? q.type === 'poll' && !pending.confirm
                      ? 'Голос ще не підтверджено'
                      : 'Зберігаємо…'
                    : q.answered
                      ? 'Відповідь збережено'
                      : view.free
                        ? 'Без відповіді'
                        : ''}
            </p>
            {view.progress && view.position < view.total && (
              <button
                className="button primary"
                disabled={blocked}
                onClick={() =>
                  session.current?.navigate(
                    view.progress?.[view.position].questionId ?? '',
                  )
                }
              >
                Далі
              </button>
            )}
            <button
              className="button secondary"
              disabled={blocked}
              onClick={() => session.current?.finish()}
            >
              Завершити тест
            </button>
          </div>
          {skipped && (
            <Dialog
              title="Є пропущені запитання"
              onDismiss={() => session.current?.dismiss()}
            >
              <div className="dialog-form">
                <p>
                  Є відповіді на {view.total - skipped.length} із {view.total}{' '}
                  запитань. За пропущені запитання отримаєш 0 балів.
                </p>
                {view.free && (
                  <div className="question-nav">
                    {skipped.map((p) => (
                      <button
                        key={p.id}
                        disabled={blocked}
                        onClick={() => session.current?.navigate(p.id)}
                      >
                        {p.number}
                      </button>
                    ))}
                  </div>
                )}
                <Timers view={view} offline={offline} />
                <button
                  className="button primary"
                  disabled={busy}
                  onClick={() => session.current?.dismiss()}
                >
                  Повернутися
                </button>
                <button
                  className="button secondary"
                  disabled={blocked}
                  onClick={() => session.current?.finish(true)}
                >
                  Завершити тест
                </button>
              </div>
            </Dialog>
          )}
        </>
      )}
      {!view && status !== 'opening' && (
        <Link className="button secondary" to="/#catalog">
          До каталогу
        </Link>
      )}
    </section>
  )
}
export default function AttemptPage() {
  const { attemptId } = useParams()
  const id = z.guid().safeParse(attemptId).data
  return id ? (
    <Attempt key={id} id={id} />
  ) : (
    <NotFoundPage title="Спробу не знайдено" />
  )
}
