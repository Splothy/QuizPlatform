import { useRef } from 'react'
import { useNavigate } from 'react-router'
import { useMutation } from '@tanstack/react-query'
import { z } from 'zod'
import { post, HttpError } from '../../shared/api/httpClient'
import type { Rules } from '../../shared/api/publicationApi'
import { rememberEpoch, tabId } from './attemptApi'

const started = z.object({ attemptId: z.guid(), epoch: z.int().optional() })
function reason(error: Error) {
  if (!(error instanceof HttpError))
    return 'Немає підтвердження від сервера. Повтори запит, коли зв’язок відновиться.'
  if (error.status === 404) return 'Квіз або запрошення більше недоступні.'
  if (error.status === 409)
    return 'Умови або доступні спроби змінилися. Відкрий правила ще раз.'
  return error.message
}
export default function StartAttempt({
  data,
  quizId,
  guest = false,
  name,
}: {
  data: Rules & { runId?: string; key?: string }
  quizId?: string
  guest?: boolean
  name?: string
}) {
  const navigate = useNavigate()
  const requestId = useRef<string | null>(null)
  const { active } = data
  const start = useMutation({
    gcTime: 0,
    mutationFn: async (player: string) => {
      if (active) return { attemptId: active.id, epoch: active.epoch }
      requestId.current ??= crypto.randomUUID()
      const path = quizId
        ? '/quizzes/' + encodeURIComponent(quizId)
        : '/runs/' + data.runId
      return started.parse(
        await post(path + '/attempts', {
          requestId: requestId.current,
          tabId: tabId(),
          versionId: data.versionId,
          key: data.key,
          name: player || undefined,
        }),
      )
    },
    onSuccess: async ({ attemptId, epoch }) => {
      if (epoch) rememberEpoch(attemptId, epoch)
      await navigate('/attempts/' + attemptId, {
        state: data.key ? { invite: data.key, run: data.runId } : null,
      })
    },
  })
  if (
    active
      ? !active.sameDevice
      : data.votingClosed || data.remaining === 0 || !data.questionCount
  )
    return null
  return (
    <form
      className="dialog-form"
      onSubmit={(e) => {
        e.preventDefault()
        if (!start.isPending)
          start.mutate(
            name ??
              String(new FormData(e.currentTarget).get('name') ?? '').trim(),
          )
      }}
    >
      {!active && guest && quizId && (
        <label className="auth-field">
          Ім’я у грі
          <input name="name" maxLength={30} placeholder="Гравець" />
        </label>
      )}
      {start.error && <p role="alert">{reason(start.error)}</p>}
      <button className="button primary" disabled={start.isPending}>
        {start.isPending
          ? 'Відкриваємо…'
          : active
            ? 'Продовжити тест'
            : start.isError
              ? 'Повторити запит'
              : 'Почати тест'}
      </button>
    </form>
  )
}
