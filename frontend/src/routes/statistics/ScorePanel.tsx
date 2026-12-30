import { useState } from 'react'
import { Link, useLocation } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { z } from 'zod'
import { sessionQuery } from '../../shared/api/accountApi'
import { HttpError } from '../../shared/api/httpClient'
import Pagination from '../../shared/components/Pagination'
import Icon from '../../shared/components/Icon'
import {
  resultQuery,
  reportQuery,
  board,
  size,
  date,
  elapsed,
  percent,
  type Result,
  type Detail,
} from './resultsApi'
import AttemptHistory from './AttemptHistory'
import DistributionList from './DistributionList'
import './statistics.css'

function Answers({ rows }: { rows: Detail[] }) {
  return (
    <details className="stat-section">
      <summary>Відповіді за запитаннями</summary>
      {rows.map((row, i) => {
        const { answer, key, score } = row
        const names = new Map(
          row.options?.map((o, index) => [
            o.id,
            o.text || o.image?.alt || 'Варіант ' + (index + 1),
          ]),
        )
        const label = (id: string) => names.get(id) ?? '—'
        const given =
          answer?.text ??
          answer?.selected
            ?.map(label)
            .join(row.type === 'order' ? ' → ' : ', ') ??
          Object.entries(answer?.matches ?? {})
            .map(([id, m]) => label(id) + ' — ' + m)
            .join(', ')
        const correct =
          key?.accepted?.join(' / ') ??
          key?.order?.map(label).join(' → ') ??
          key?.pairs?.map((p) => label(p.id) + ' — ' + p.match).join(', ') ??
          key?.correct?.map(label).join(', ')
        return (
          <section className="stat-detail" key={row.id}>
            <h3>
              {i + 1}. {row.text || 'Запитання із зображенням'}
            </h3>
            <p className="stat-meta">
              {score ? (
                <>
                  <strong>
                    {!answer
                      ? 'Пропуск'
                      : score.correct
                        ? 'Правильно'
                        : score.points
                          ? 'Частково правильно'
                          : 'Неправильно'}
                  </strong>{' '}
                  · {score.points} / {score.maximum} ·{' '}
                </>
              ) : null}
              {elapsed(row.elapsedMs)}
            </p>
            <p>Відповідь — {given || 'не надано'}</p>
            {correct && (
              <p>
                Правильна відповідь — <strong>{correct}</strong>
              </p>
            )}
          </section>
        )
      })}
    </details>
  )
}
export function Ranking({
  path,
  user,
  catalog,
}: {
  path: string
  user: string
  catalog: boolean
}) {
  const [page, setPage] = useState(1)
  const query = useQuery(
    reportQuery(
      user,
      path + '/leaderboard?pageSize=' + size + '&page=' + page,
      board,
    ),
  )
  if (query.isPending) return <p>Завантаження рейтингу…</p>
  if (query.isError) return <p>Рейтинг зараз недоступний.</p>
  return (
    <>
      {!query.data.total && <p>У рейтингу ще немає результатів.</p>}
      <ol className="stat-ranking">
        {query.data.items.map((r) => (
          <li key={r.place}>
            <b>{r.place}</b>
            <span>{r.name}</span>
            <strong>
              {catalog ? percent(r.percent) : r.points + ' / ' + r.maximum}
            </strong>
            <span>
              {catalog
                ? r.averageMs == null
                  ? '—'
                  : elapsed(r.averageMs) + ' / пит.'
                : elapsed(r.durationMs)}
            </span>
          </li>
        ))}
      </ol>
      <Pagination
        page={page}
        pages={Math.ceil(query.data.total / size)}
        onChange={setPage}
        label="Сторінки рейтингу"
      />
    </>
  )
}
function Personal({
  data,
  user,
  id,
}: {
  data: Result
  id: string
  user: string
}) {
  const [ranking, setRanking] = useState(false)
  const [history, setHistory] = useState(false)
  const location = useLocation()
  const invitation = z
    .object({ invite: z.guid(), run: z.guid() })
    .safeParse(location.state).data
  const path = data.catalog
    ? data.quizId && '/quizzes/' + data.quizId
    : data.runId && '/runs/' + data.runId
  const retry = data.catalog
    ? path
    : invitation && invitation.run === data.runId
      ? '/join#' + invitation.invite
      : '/join'
  return (
    <>
      {data.showBoard && path && (
        <details
          className="stat-section"
          onToggle={(e) => setRanking(e.currentTarget.open)}
        >
          <summary>
            {data.catalog ? 'Рейтинг за 7 днів' : 'Рейтинг запуску'}
          </summary>
          {ranking && (
            <Ranking path={path} user={user} catalog={!!data.catalog} />
          )}
        </details>
      )}
      {data.participantId && (
        <details
          className="stat-section"
          onToggle={(e) => setHistory(e.currentTarget.open)}
        >
          <summary>Історія спроб · {data.completed}</summary>
          {history && (
            <AttemptHistory
              user={user}
              participantId={data.participantId}
              bestAt={data.bestAt}
              current={id}
            />
          )}
        </details>
      )}
      {data.canRetry && retry && (
        <Link className="button primary" state={location.state} to={retry}>
          {retry === '/join' ? 'Ввести код повторно' : 'Пройти ще раз'}
        </Link>
      )}
    </>
  )
}
function Summary({ data, owner }: { data: Result; owner: boolean }) {
  const graded = !data.thanks && !!data.maximum && data.points != null
  const value =
    data.percent ??
    (graded ? (100 * Number(data.points)) / Number(data.maximum) : 0)
  return (
    <div className="stat-summary">
      {graded ? (
        <div
          className="stat-ring"
          role="img"
          aria-label={'Результат ' + percent(value)}
          style={{
            background:
              'conic-gradient(var(--yellow) ' +
              Math.max(0, Math.min(value, 100)) +
              '%, var(--line) 0)',
          }}
        >
          <span>{percent(value)}</span>
        </div>
      ) : (
        <Icon name="check" />
      )}
      <div>
        {owner && <h3>{data.name || 'Учасник'}</h3>}
        {data.quizTitle && (
          <p>
            {data.quizTitle} · Варіант {data.variant}
          </p>
        )}
        {graded ? (
          <strong className="stat-total">
            {data.points} з {data.maximum} балів
          </strong>
        ) : (
          <strong className="stat-total">
            {owner ? 'Опитування завершено' : 'Дякуємо за участь в опитуванні!'}
          </strong>
        )}
        {data.durationMs != null && (
          <p>Час проходження — {elapsed(data.durationMs)}</p>
        )}
        {data.finishedAt && <p>{date(data.finishedAt)}</p>}
        {graded && data.correct != null && data.incorrect != null && (
          <p>
            Правильних {data.correct} · Неправильних {data.incorrect}
          </p>
        )}
        {data.place != null && (
          <p>
            Місце в рейтингу — <strong>{data.place}</strong>
          </p>
        )}
        {graded &&
        data.bestPoints != null &&
        data.completed &&
        data.completed > 1 ? (
          <p>
            Найкраща спроба —{' '}
            <strong>
              {data.bestPoints} / {data.maximum}
            </strong>
            {data.bestDurationMs != null &&
              ' за ' + elapsed(data.bestDurationMs)}
          </p>
        ) : null}
      </div>
    </div>
  )
}
export default function ScorePanel({
  id,
  owner = false,
}: {
  id: string
  owner?: boolean
}) {
  const session = useQuery({ ...sessionQuery, staleTime: 60000 })
  const user = session.data?.id ?? 'guest'
  const query = useQuery({
    ...resultQuery(user, id, owner),
    enabled: session.isSuccess,
  })
  if (session.isError || query.isError) {
    const missing =
      query.error instanceof HttpError && query.error.status === 404
    return (
      <div role="alert">
        {missing
          ? 'Спроба недоступна або термін деталізації минув.'
          : 'Не вдалося отримати результат.'}
        {!missing && (
          <button
            className="button secondary"
            onClick={() => void (session.isError ? session : query).refetch()}
          >
            Повторити
          </button>
        )}
      </div>
    )
  }
  if (!query.data) return <p role="status">Отримуємо результат…</p>
  const data = query.data
  return (
    <div className="stat-stack">
      <Summary data={data} owner={owner} />
      {data.available === false ? (
        <p>Строк деталізації завершився. Збережено лише підсумок.</p>
      ) : (
        <>
          {!!data.details?.length && <Answers rows={data.details} />}
          {data.details === null && !data.thanks && (
            <p>Автор не відкрив правильні відповіді.</p>
          )}
          {data.statistics && (
            <details className="stat-section">
              <summary>Статистика запитань</summary>
              <DistributionList data={data.statistics} />
            </details>
          )}
          {!owner && <Personal data={data} id={id} user={user} />}
        </>
      )}
    </div>
  )
}
