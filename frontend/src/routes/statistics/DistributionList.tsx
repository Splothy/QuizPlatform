import type { ReactNode } from 'react'
import { date, percent, type Distribution } from './resultsApi'

function Bar({
  label,
  votes,
  value,
}: {
  label: string
  votes: number
  value: number
}) {
  return (
    <div className="stat-bar">
      <span>{label}</span>
      <strong>
        {votes} · {percent(value)}
      </strong>
      <progress aria-label={label} value={value} max={100} />
    </div>
  )
}
export default function DistributionList({
  data,
  closePoll,
}: {
  data: Distribution
  closePoll?: (id: string) => ReactNode
}) {
  const polls = new Map(data.polls.map((p) => [p.questionId, p]))
  const questions = new Map(data.questions.map((q) => [q.question, q]))
  const votes = new Map(
    data.choices.map((c) => [c.question + '/' + c.choice, c]),
  )
  if (!data.labels?.length)
    return <p>Детальні дані цієї версії більше недоступні.</p>
  return (
    <div className="stat-distributions">
      {data.labels.map((q) => {
        const poll = polls.get(q.id)
        const stats = questions.get(q.id)
        const hidden = poll?.anonymous && (!poll.ended || poll.total < 5)
        const counts = new Map(poll?.distribution?.map((v) => [v.id, v]))
        return (
          <section key={q.id}>
            <h4>
              {q.number}. {q.text || 'Запитання із зображенням'}
            </h4>
            {poll ? (
              <>
                <p>
                  {poll.anonymous ? 'Анонімне опитування' : 'Опитування'} ·
                  Учасників {poll.total} ·{' '}
                  {poll.ended
                    ? 'Закрито'
                    : poll.closesAt
                      ? 'До ' + date(poll.closesAt)
                      : 'Відкрите'}
                </p>
                {hidden && (
                  <p>
                    {!poll.ended
                      ? 'Розподіл доступний після закриття за наявності щонайменше 5 голосів.'
                      : 'Розподіл приховано, бо проголосували менше 5 учасників.'}
                  </p>
                )}
              </>
            ) : stats ? (
              <p>
                Відповідей {stats.total} · Правильних {stats.correct} (
                {percent(stats.percent)})
              </p>
            ) : (
              <p>Немає збережених відповідей.</p>
            )}
            {!hidden &&
              (poll ? poll.distribution : stats) &&
              q.options?.map((o, i) => {
                const row = poll
                  ? counts.get(o.id)
                  : votes.get(q.id + '/' + o.id)
                return (
                  <Bar
                    key={o.id}
                    label={o.text || o.image?.alt || 'Варіант ' + (i + 1)}
                    votes={row?.votes ?? 0}
                    value={row?.percent ?? 0}
                  />
                )
              })}
            {poll && !poll.ended && closePoll?.(q.id)}
          </section>
        )
      })}
    </div>
  )
}
