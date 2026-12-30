import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { z } from 'zod'
import { useNavigate } from 'react-router'
import '../join/join.css'
import RunSettings from './RunSettings'
import { runSettings } from './runInput'
import { HttpError, post } from '../../shared/api/httpClient'
import { libraryError, quizPath, type Quiz } from './libraryApi'

const checks = z.object({ id: z.guid(), warnings: z.array(z.string()) })
const result = z.object({
  run: z.object({
    id: z.guid(),
    key: z.guid(),
    code: z.string().regex(/^\d{6}$/),
    capacity: z.int().optional(),
    closesAt: z.string().nullish(),
  }),
})
const warnings: Record<string, string> = {
  'guest-cookie-limit': 'Гість може обійти ліміт спроб, очистивши cookie.',
  'copy-includes-keys': 'Копіювання відкриває правильні відповіді.',
  'answers-before-retry':
    'Перед повторною спробою учасник може побачити відповіді.',
  'score-reveals-answer': 'Оцінка за одне запитання може підказати відповідь.',
  'ranking-may-reveal-answer':
    'Місце в рейтингу може підказати правильну відповідь.',
}
export default function Launch({
  quiz,
  setBusy,
}: {
  quiz: Quiz
  setBusy: (busy: boolean) => void
}) {
  const navigate = useNavigate()
  const [live, setLive] = useState(false)

  const path = quizPath(quiz.id) + '/runs'
  const check = useMutation({
    mutationFn: async (data: ReturnType<typeof runSettings>) =>
      checks.parse(await post(path + '?check=true', data)),
    gcTime: 0,
  })
  const create = useMutation({
    mutationFn: async (
      data: ReturnType<typeof runSettings> & { versionId: string },
    ) => result.parse(await post(path, data)).run,
    onSuccess: (run) => {
      if (live) void navigate('/live/' + run.id)
    },
    onMutate: () => setBusy(true),
    onSettled: () => setBusy(false),
    gcTime: 0,
  })
  if (create.data)
    return live ? (
      <p role="status">Відкриваємо лобі…</p>
    ) : (
      <Invitation run={create.data} />
    )
  const error = check.error ?? create.error
  const reason = error instanceof HttpError ? error.problem.title : null
  const verified = check.data
  return (
    <>
      {quiz.hasUnpublishedChanges && (
        <p role="status">
          Запуститься остання публікація. Нові правки залишаться в чернетці.
        </p>
      )}
      <form
        hidden={!!verified}
        onSubmit={(e) => {
          e.preventDefault()
          if (!check.isPending) check.mutate(runSettings(e.currentTarget, live))
        }}
      >
        <fieldset disabled={check.isPending} className="dialog-form launch">
          <legend>Режим</legend>
          <div className="mode-picker">
            <label>
              <input
                type="radio"
                name="mode"
                checked={!live}
                onChange={() => setLive(false)}
              />{' '}
              Самостійно
            </label>
            <label>
              <input
                type="radio"
                name="mode"
                checked={live}
                onChange={() => setLive(true)}
              />{' '}
              Наживо
            </label>
          </div>
          <RunSettings key={String(live)} live={live} />
          <button className="button primary" type="submit">
            {check.isPending ? 'Перевіряємо…' : 'Перевірити запуск'}
          </button>
        </fieldset>
      </form>
      {error && (
        <p role="alert">
          {reason === 'Invalid closing date.'
            ? 'Перевір дату закриття. Вона має бути в майбутньому в межах строку запрошення.'
            : reason === 'Publication changed. Read the rules again.'
              ? 'Публікація змінилася. Онови бібліотеку.'
              : libraryError(error)}
        </p>
      )}
      {verified && (
        <>
          <strong>{live ? 'Гра наживо' : 'Самостійне проходження'}</strong>
          {!live && check.variables && (
            <p>
              Спроб на учасника —{' '}
              {check.variables.rules.limit ?? 'без обмежень'}.{' '}
              {check.variables.closesAt
                ? 'Доступ до ' +
                  new Date(check.variables.closesAt).toLocaleString('uk-UA')
                : 'Доступ на 30 днів.'}
            </p>
          )}
          <p>
            {check.variables?.rules.allowGuests
              ? 'Доступ за запрошенням для всіх, включно з гостями.'
              : 'Тільки для зареєстрованих гравців.'}
          </p>
          {verified.warnings.map((w) => (
            <p key={w}>{warnings[w] ?? 'Перевір правила гри.'}</p>
          ))}
          {verified.id !== quiz.publishedId ? (
            <p role="alert">Публікація змінилася. Онови бібліотеку.</p>
          ) : (
            <button
              disabled={create.isPending}
              className="button primary"
              onClick={() => {
                if (check.variables)
                  create.mutate({ ...check.variables, versionId: verified.id })
              }}
            >
              {create.isPending
                ? 'Створення…'
                : live
                  ? 'Створити лобі'
                  : 'Створити запрошення'}
            </button>
          )}
          <button
            disabled={create.isPending}
            onClick={() => {
              check.reset()
              create.reset()
            }}
          >
            Змінити налаштування
          </button>
        </>
      )}
    </>
  )
}

function Invitation({ run }: { run: z.infer<typeof result>['run'] }) {
  const link = window.location.origin + '/join#' + run.key
  const [copied, setCopied] = useState('')
  return (
    <div className="dialog-form">
      <p role="status">Самостійний запуск створено</p>
      <div className="invite-code">
        Код приєднання
        <strong className="run-code">
          {run.code.slice(0, 3)} {run.code.slice(3)}
        </strong>
      </div>
      <label className="auth-field">
        Посилання
        <input
          readOnly
          value={link}
          onFocus={(e) => e.currentTarget.select()}
        />
      </label>
      <button
        className="button primary"
        onClick={async () => {
          try {
            await navigator.clipboard.writeText(link)
            setCopied('Посилання скопійовано.')
          } catch {
            setCopied('Виділи посилання й скопіюй його вручну.')
          }
        }}
      >
        Скопіювати посилання
      </button>
      {copied && <p role="status">{copied}</p>}
      {run.closesAt && (
        <p>Доступ до {new Date(run.closesAt).toLocaleString('uk-UA')}</p>
      )}
    </div>
  )
}
