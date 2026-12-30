import { useState } from 'react'
import { z } from 'zod'
import { date, field, useAdminQuery } from './adminApi'
import { ActivityChart, HourChart } from './Charts'
import DailyTable from './DailyTable'
import { Data } from './Shared'

const labels = {
  registrations: 'Реєстрації',
  blocks: 'Блокування',
  deletions: 'Видалення',
  activeUsers: 'Активні користувачі',
  guests: 'Гості',
  guestPercent: 'Частка гостей, %',
  createdQuizzes: 'Створені квізи',
  publishedQuizzes: 'Публікації',
  copies: 'Копії',
  started: 'Розпочаті спроби',
  completed: 'Завершені спроби',
  repeatAttempts: 'Повторні спроби',
  soloAttempts: 'Самостійні спроби',
  liveAttempts: 'Спроби наживо',
  completionPercent: 'Завершено, %',
  averageSeconds: 'Середній час, с',
  averageScorePercent: 'Середній результат, %',
  invitationRuns: 'Запуски за кодом',
  liveGames: 'Ігри наживо',
  cancelledGames: 'Анульовані ігри',
  averageAudience: 'Середня аудиторія',
  peakAudience: 'Пік аудиторії',
  peakConnected: 'Пік підключень',
  averageGameSeconds: 'Середня тривалість гри, с',
  reconnects: 'Перепідключення',
  hostLosses: 'Втрати зв’язку з ведучим',
}
const totals = {
  users: 'Користувачі',
  blocked: 'Заблоковані',
  deleted: 'Видалені',
  dailyActive: 'Активні за добу',
  weeklyActive: 'Активні за тиждень',
  monthlyActive: 'Активні за місяць',
  quizzes: 'Квізи',
  published: 'Опубліковані',
  private: 'Приватні',
  drafts: 'Чернетки',
  copies: 'Копії',
  averageQuestions: 'Середня кількість запитань',
}
const groupNames = {
  profiles: 'Профілі',
  registrationMethods: 'Способи реєстрації',
  questionTypes: 'Типи запитань',
}
const metrics = z.record(z.string(), z.number().nullable())
const period = z.object({ from: z.string(), to: z.string(), metrics })
const popular = z.array(
  z.object({ id: z.guid(), name: z.string(), players: z.int() }),
)
const report = z.object({
  generatedAt: z.string(),
  current: period,
  previous: period,
  inventory: z.record(z.string(), z.union([z.number().nullable(), metrics])),
  popularQuizzes: popular,
  popularCategories: popular,
  peakHours: z.array(z.object({ hour: z.int(), games: z.int() })),
  daily: z.array(z.object({ day: z.string(), metrics })),
})
const online = z.object({
  asOf: z.string(),
  rooms: z.int(),
  games: z.int(),
  players: z.int(),
  hosts: z.int(),
})
function format(n: number | null | undefined) {
  return n?.toLocaleString('uk-UA', { maximumFractionDigits: 2 }) ?? '—'
}
function Ranking({
  title,
  items,
}: {
  title: string
  items: z.infer<typeof popular>
}) {
  return (
    <>
      <h2>{title}</h2>
      {items.length ? (
        <dl className="ranked">
          {items.map((row) => (
            <div key={row.id}>
              <dt>{row.name}</dt>
              <dd>
                {format(row.players)}
                <span
                  aria-hidden="true"
                  style={{
                    width:
                      (100 * row.players) /
                        Math.max(items[0]?.players ?? 1, 1) +
                      '%',
                  }}
                />
              </dd>
            </div>
          ))}
        </dl>
      ) : (
        <p>Поки немає проходжень.</p>
      )}
    </>
  )
}
export default function Analytics() {
  const [period, setPeriod] = useState('7d')
  const [range, setRange] = useState('period=7d')
  const [error, setError] = useState('')
  const query = useAdminQuery('analytics?' + range, report)
  const now = useAdminQuery('analytics/online', online)
  const today = new Date().toISOString().slice(0, 10)
  return (
    <>
      <Data query={now}>
        {(s) => (
          <div className="adm-total">
            <span>
              Онлайн · {s.players} гравців · {s.hosts} ведучих · {s.rooms}{' '}
              кімнат · {s.games} ігор
            </span>
            <button
              onClick={() => void now.refetch()}
              disabled={now.isFetching}
            >
              Оновити онлайн
            </button>
          </div>
        )}
      </Data>
      <form
        className="adm-tools"
        onSubmit={(event) => {
          event.preventDefault()
          const data = new FormData(event.currentTarget)
          const from = field(data, 'from'),
            to = field(data, 'to')
          if (
            period === 'custom' &&
            (from > to || Date.parse(to) - Date.parse(from) >= 366 * 86400000)
          ) {
            setError('Виберіть від 1 до 366 днів поспіль.')
            return
          }
          setError('')
          const next =
            'period=' +
            period +
            (period === 'custom' ? '&from=' + from + '&to=' + to : '')
          if (next === range) void query.refetch()
          else setRange(next)
        }}
      >
        <select
          aria-label="Період"
          value={period}
          onChange={(e) => {
            setPeriod(e.target.value)
            setError('')
          }}
        >
          <option value="today">Сьогодні</option>
          <option value="7d">7 днів</option>
          <option value="30d">30 днів</option>
          <option value="custom">Власний період</option>
        </select>
        {period === 'custom' && (
          <>
            <input
              type="date"
              name="from"
              aria-label="Початок"
              max={today}
              required
            />
            <input
              type="date"
              name="to"
              aria-label="Кінець"
              max={today}
              required
            />
          </>
        )}
        <button className="button primary" disabled={query.isFetching}>
          Показати
        </button>
      </form>
      {error && <p role="alert">{error}</p>}
      <Data query={query}>
        {({
          current,
          previous,
          generatedAt,
          inventory,
          daily,
          popularQuizzes,
          popularCategories,
          peakHours,
        }) => (
          <>
            <p>
              Період · {current.from} — {current.to} UTC
            </p>
            <small>
              Попередній · {previous.from} — {previous.to} UTC · Оновлено{' '}
              {date(generatedAt)}
            </small>
            <ActivityChart daily={daily} />
            <details>
              <summary>Порівняння з попереднім періодом</summary>
              <table>
                <thead>
                  <tr>
                    <th>Показник</th>
                    <th>Поточний</th>
                    <th>Попередній</th>
                  </tr>
                </thead>
                <tbody>
                  {Object.entries(labels).map(([key, label]) => (
                    <tr key={key}>
                      <th scope="row">{label}</th>
                      <td>{format(current.metrics[key])}</td>
                      <td>{format(previous.metrics[key])}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </details>
            <DailyTable key={current.from + current.to} daily={daily} />
            <h2>Стан платформи</h2>
            <dl>
              {Object.entries(totals).map(([key, label]) => {
                const n = inventory[key]
                return (
                  <div key={key}>
                    <dt>{label}</dt>
                    <dd>{format(typeof n === 'number' ? n : null)}</dd>
                  </div>
                )
              })}
            </dl>
            {Object.entries(groupNames).map(([key, label]) => {
              const values = inventory[key]
              return (
                values &&
                typeof values === 'object' && (
                  <details key={key}>
                    <summary>{label}</summary>
                    <dl>
                      {Object.entries(values).map(([k, n]) => (
                        <div key={k}>
                          <dt>{k}</dt>
                          <dd>{format(n)}</dd>
                        </div>
                      ))}
                    </dl>
                  </details>
                )
              )
            })}
            <Ranking
              title="Популярні квізи за учасниками"
              items={popularQuizzes}
            />
            <Ranking
              title="Категорії за учасниками"
              items={popularCategories}
            />
            <HourChart hours={peakHours} />
          </>
        )}
      </Data>
    </>
  )
}
