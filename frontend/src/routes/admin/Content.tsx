import { useState } from 'react'
import { z } from 'zod'
import Dialog from '../../shared/components/Dialog'
import { useAccount } from '../account/useAccount'
import { Preview } from '../library/QuizDialog'
import '../library/library.css'
import { Action, BlockFields, List, Reason } from './Shared'
import { blockInput, date, field } from './adminApi'

const quiz = z.object({
  id: z.guid(),
  ownerId: z.guid(),
  title: z.string(),
  nickname: z.string(),
  isDraft: z.boolean(),
  isBlocked: z.boolean(),
  ownerBlocked: z.boolean(),
  isHidden: z.boolean(),
  reviewRequestedAt: z.string().nullable(),
  deletedAt: z.string().nullable(),
  deletedWithOwner: z.boolean(),
  needsModeration: z.boolean(),
  questionCount: z.int(),
})
const report = z.object({
  id: z.guid(),
  quizId: z.guid().nullable(),
  nickname: z.string().nullable(),
  title: z.string().nullable(),
  reason: z.string(),
  comment: z.string().nullable(),
  createdAt: z.string(),
  closedAt: z.string().nullable(),
  decision: z.string().nullable(),
  active: z.int(),
  canBlockUser: z.boolean(),
  canModerateQuiz: z.boolean(),
  canBlockQuiz: z.boolean(),
})
const reasons: Record<string, string> = {
  errors: 'Помилки',
  abuse: 'Образи',
  spam: 'Спам',
  copyright: 'Авторське право',
  fraud: 'Шахрайство',
  images: 'Зображення',
  other: 'Інше',
}
const actions = {
  dismiss: 'Відхилити скаргу',
  warn: 'Попередити',
  hide: 'Приховати',
  show: 'Скасувати приховування',
  block: 'Заблокувати квіз',
  trash: 'Перемістити в кошик',
  restore: 'Відновити квіз',
  approve: 'Схвалити й розблокувати',
  reject: 'Відхилити виправлення',
  clear: 'Завершити перевірку копії',
  blockUser: 'Заблокувати користувача',
}
type Decision = keyof typeof actions
type Selection = { path: string; title: string; choices: Decision[] }
function Moderate({
  selection,
  close,
}: {
  selection: Selection
  close: () => void
}) {
  const [decision, setDecision] = useState('')
  return (
    <Action
      title="Модерація"
      submit="Підтвердити рішення"
      close={close}
      build={(form) => ({
        path: selection.path,
        data: {
          action: decision,
          reason: field(form, 'reason'),
          block: decision === 'blockUser' ? blockInput(form) : undefined,
        },
      })}
    >
      <strong>{selection.title}</strong>
      <label>
        Дія
        <select
          value={decision}
          required
          onChange={(e) => setDecision(e.target.value)}
        >
          <option value="">Оберіть дію</option>
          {selection.choices.map((key) => (
            <option key={key} value={key}>
              {actions[key]}
            </option>
          ))}
        </select>
      </label>
      {decision === 'trash' && (
        <p>Через 24 години квіз і результати буде видалено остаточно.</p>
      )}
      <Reason />
      {decision === 'blockUser' && <BlockFields />}
    </Action>
  )
}
function Review({ data, id }: { data: Selection; id?: string | null }) {
  const [open, setOpen] = useState<'preview' | 'decision'>()
  const close = () => setOpen(undefined)
  return (
    <div className="adm-buttons">
      {id && <button onClick={() => setOpen('preview')}>Переглянути</button>}
      {data.choices.length > 0 && (
        <button
          className="button secondary"
          onClick={() => setOpen('decision')}
        >
          Розглянути
        </button>
      )}
      {open === 'decision' && <Moderate selection={data} close={close} />}
      {open === 'preview' && id && (
        <Dialog title={data.title} onDismiss={close}>
          <div className="dialog-form shelf-dialog">
            <Preview id={id} />
          </div>
        </Dialog>
      )}
    </div>
  )
}
export function Quizzes() {
  const { user } = useAccount()
  return (
    <List
      path="quizzes"
      schema={quiz}
      search="Назва чи нікнейм"
      ids={['ownerId']}
      filters={{
        status: {
          '': 'Усі квізи',
          blocked: 'Заблоковані',
          hidden: 'Приховані',
          review: 'На перевірці',
          copies: 'Копії на перевірці',
          trash: 'Кошик',
        },
      }}
    >
      {(q) => {
        const choices: Decision[] = []
        if (q.ownerId !== user.id || user.role === 'SuperAdmin') {
          if (q.deletedAt) {
            if (!q.deletedWithOwner) choices.push('restore')
          } else {
            if (q.reviewRequestedAt) choices.push('approve', 'reject')
            if (q.needsModeration) choices.push('clear')
            choices.push('warn', q.isHidden ? 'show' : 'hide')
            if (!q.isBlocked) choices.push('block')
            choices.push('trash')
          }
        }
        return (
          <>
            <div>
              <h3>{q.title || 'Без назви'}</h3>
              <p>
                {q.nickname} · Запитань {q.questionCount}
              </p>
              <small>
                {[
                  q.isDraft ? 'Чернетка' : 'Опубліковано',
                  q.isHidden && 'Приховано',
                  q.isBlocked && 'Заблоковано',
                  q.ownerBlocked && 'Заблоковано з автором',
                  q.reviewRequestedAt && 'На перевірці',
                  q.needsModeration && 'Перевірка копії',
                  q.deletedAt && 'У кошику з ' + date(q.deletedAt),
                ]
                  .filter(Boolean)
                  .join(' · ')}
              </small>
            </div>
            <Review
              id={q.deletedAt ? null : q.id}
              data={{
                path: '/admin/quizzes/' + q.id + '/moderate',
                title: q.title + ' · ' + q.nickname,
                choices,
              }}
            />
          </>
        )
      }}
    </List>
  )
}

export function Reports() {
  return (
    <List
      path="reports"
      schema={report}
      search="Причина чи коментар"
      filters={{ closed: { '': 'Відкриті скарги', true: 'Закриті скарги' } }}
    >
      {(r) => {
        const choices: Decision[] = []
        if (!r.closedAt) {
          choices.push('dismiss')
          if (!r.quizId || r.canModerateQuiz) choices.push('warn')
          if (r.canModerateQuiz) choices.push('hide', 'trash')
          if (r.canBlockQuiz) choices.push('block')
          if (r.canBlockUser) choices.push('blockUser')
        }
        const title =
          [r.title, r.nickname].filter(Boolean).join(' · ') ||
          'Недоступний об’єкт'
        return (
          <>
            <div>
              <h3>{title}</h3>
              <p>
                {reasons[r.reason] ?? r.reason} · {date(r.createdAt)}
              </p>
              {r.comment && <p>{r.comment}</p>}
              <small>
                {r.closedAt
                  ? 'Закрито ' +
                    date(r.closedAt) +
                    ' · ' +
                    (Object.entries(actions).find(
                      ([k]) => k === r.decision,
                    )?.[1] ?? r.decision)
                  : 'Активних скарг · ' + r.active}
              </small>
            </div>
            <Review
              id={r.canModerateQuiz ? r.quizId : null}
              data={{
                path: '/admin/reports/' + r.id + '/decision',
                title,
                choices,
              }}
            />
          </>
        )
      }}
    </List>
  )
}

const game = z.object({
  id: z.guid(),
  hostId: z.guid(),
  host: z.string().nullable(),
  title: z.string().nullable(),
  phase: z.string(),
  players: z.int(),
  capacity: z.int(),
  pausedAt: z.string().nullable(),
  startedAt: z.string().nullable(),
})
const phases: Record<string, string> = {
  Lobby: 'Лобі',
  Question: 'Запитання',
  Review: 'Відповіді',
  Board: 'Рейтинг',
}
export function Games() {
  const [selected, setSelected] = useState<z.infer<typeof game>>()
  return (
    <>
      <List path="live-games" schema={game}>
        {(g) => (
          <>
            <div>
              <h3>
                {g.title ?? 'Гра наживо'}{' '}
                <span>
                  {g.pausedAt ? 'Пауза' : (phases[g.phase] ?? g.phase)}
                </span>
              </h3>
              <p>Ведучий · {g.host ?? g.hostId}</p>
              <small>
                Гравці {g.players} / {g.capacity}
                {g.startedAt && ' · Початок ' + date(g.startedAt)}
              </small>
            </div>
            <button className="button secondary" onClick={() => setSelected(g)}>
              Анулювати
            </button>
          </>
        )}
      </List>
      {selected && (
        <Action
          close={() => setSelected(undefined)}
          title="Анулювати гру?"
          submit="Анулювати гру"
          build={() => ({ path: '/admin/runs/' + selected.id + '/stop' })}
        >
          <strong>
            {selected.title} · {selected.host}
          </strong>
          <p>
            Гру буде зупинено для всіх учасників. Результати не зарахуються.
          </p>
        </Action>
      )}
    </>
  )
}
