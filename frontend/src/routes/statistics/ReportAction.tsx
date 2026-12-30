import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { post } from '../../shared/api/httpClient'
import { useAccount } from '../account/useAccount'
import type { Run } from './ownerApi'

type Action =
  | { kind: 'extra'; run: Run; person: string; extra: number }
  | { kind: 'close'; run: Run }
  | { kind: 'poll'; quiz: string; question: string }

const labels = {
  extra: 'Додати спроби',
  close: 'Закрити доступ',
  poll: 'Закрити опитування',
}
function send(action: Action, form: FormData) {
  if (action.kind === 'poll') {
    const when = String(form.get('when') ?? '')
    return post(
      '/quizzes/' + action.quiz + '/polls/' + action.question + '/close',
      when ? { closesAt: new Date(when).toISOString() } : {},
    )
  }
  const path = '/runs/' + action.run.id
  return action.kind === 'extra'
    ? post(path + '/participants/' + action.person + '/extra-attempts', {
        count: Number(form.get('count')),
      })
    : post(path + '/close')
}
export default function ReportAction(action: Action) {
  const [open, setOpen] = useState(false)
  const { user } = useAccount()
  const client = useQueryClient()
  const change = useMutation({
    mutationFn: (form: FormData) => send(action, form),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['reports', user.id] })
      setOpen(false)
    },
  })
  if (!open)
    return (
      <div className="stat-actions">
        <button
          type="button"
          className="button secondary"
          onClick={() => {
            change.reset()
            setOpen(true)
          }}
        >
          {labels[action.kind]}
        </button>
        {change.isSuccess && <span role="status">Зміни збережено</span>}
      </div>
    )
  return (
    <form
      className="stat-stack stat-confirm"
      onSubmit={(e) => {
        e.preventDefault()
        if (!change.isPending) change.mutate(new FormData(e.currentTarget))
      }}
    >
      {action.kind === 'extra' ? (
        <label className="auth-field">
          Кількість додаткових спроб
          <input
            name="count"
            type="number"
            required
            min="1"
            max={2147483647 - (action.run.rules.limit ?? 0) - action.extra}
            defaultValue="1"
          />
        </label>
      ) : action.kind === 'poll' ? (
        <label className="auth-field">
          Час закриття за місцевим часом
          <input type="datetime-local" name="when" />
          Залиш поле порожнім, щоб закрити зараз. Після закриття голосування не
          можна поновити.
        </label>
      ) : (
        <p>
          Нові спроби стануть недоступними.{' '}
          {action.run.rules.allowFinish
            ? 'Учасники зможуть завершити розпочаті спроби.'
            : 'Поточні спроби завершаться автоматично.'}
        </p>
      )}
      {change.isError && (
        <p role="alert">
          Не вдалося зберегти зміни. Перевір дані й онови звіт.
        </p>
      )}
      <div className="stat-actions">
        <button className="button primary" disabled={change.isPending}>
          Підтвердити
        </button>
        <button
          type="button"
          className="button secondary"
          disabled={change.isPending}
          onClick={() => setOpen(false)}
        >
          Скасувати
        </button>
      </div>
    </form>
  )
}
