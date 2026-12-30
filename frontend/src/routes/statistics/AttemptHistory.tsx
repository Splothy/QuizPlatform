import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import Pagination from '../../shared/components/Pagination'
import { historyQuery, date, elapsed, size } from './resultsApi'
import './statistics.css'

export default function AttemptHistory({
  user,
  participantId,
  bestAt,
  current,
  inspect,
}: {
  user: string
  participantId: string
  bestAt?: string | null
  current?: string
  inspect?: (id: string) => void
}) {
  const [page, setPage] = useState(1)
  const query = useQuery(historyQuery(user, participantId, page))
  if (query.isPending) return <p role="status">Завантаження спроб…</p>
  if (query.isError)
    return (
      <p role="alert">
        Історія недоступна.{' '}
        <button onClick={() => void query.refetch()}>Повторити</button>
      </p>
    )
  return (
    <>
      {!query.data.total && (
        <p>Немає завершених спроб із доступною деталізацією.</p>
      )}
      <div className="stat-attempts">
        {query.data.items.map((item) => (
          <div key={item.id}>
            <div>
              <strong>{date(item.finishedAt)}</strong>
              {item.maximum != null && item.finishedAt === bestAt && (
                <span className="stat-best">Найкраща</span>
              )}
              <p>
                {item.maximum != null
                  ? item.points + ' / ' + item.maximum + ' · '
                  : ''}
                {elapsed(
                  Date.parse(item.finishedAt) - Date.parse(item.startedAt),
                )}
              </p>
            </div>
            {current === item.id ? (
              <span>Ця спроба</span>
            ) : inspect ? (
              <button
                className="button secondary"
                onClick={() => inspect(item.id)}
              >
                Переглянути
              </button>
            ) : (
              <Link
                className="button secondary"
                to={'/attempts/' + item.id + '/result'}
              >
                Переглянути
              </Link>
            )}
          </div>
        ))}
      </div>
      <Pagination
        page={page}
        pages={Math.ceil(query.data.total / size)}
        onChange={setPage}
        label="Сторінки спроб"
      />
    </>
  )
}
