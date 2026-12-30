import { z } from 'zod'
import { Link } from 'react-router'
import { bytes } from '../library/format'
import { date, useAdminQuery } from './adminApi'
import { Data, List } from './Shared'

const audit = z.object({
  id: z.int(),
  actorId: z.guid(),
  action: z.string(),
  targetId: z.guid().nullable(),
  details: z.string().nullable(),
  createdAt: z.string(),
})
export function Audit() {
  return (
    <List
      path="audit"
      schema={audit}
      ids={['actorId', 'targetId']}
      search="Назва дії"
    >
      {(row) => (
        <div>
          <h3>{row.action}</h3>
          <small>{date(row.createdAt)}</small>
          <p>
            Виконавець ·{' '}
            <Link to={'?actorId=' + row.actorId}>{row.actorId}</Link>
          </p>
          {row.targetId && (
            <p>
              Об’єкт ·{' '}
              <Link to={'?targetId=' + row.targetId}>{row.targetId}</Link>
            </p>
          )}
          {row.details && (
            <details>
              <summary>Подробиці</summary>
              <p>{row.details}</p>
            </details>
          )}
        </div>
      )}
    </List>
  )
}

const usage = z.object({
  bytes: z.int(),
  reads: z.int(),
  writes: z.int(),
  month: z.int(),
  warning: z.boolean(),
})
export function Storage() {
  const query = useAdminQuery('storage', usage)
  return (
    <Data query={query}>
      {(s) => (
        <>
          <p>
            Операції за місяць · {String(s.month).slice(4)}.
            {String(s.month).slice(0, 4)}
          </p>
          {s.warning && (
            <p role="alert">
              Використано щонайменше 80% одного з лімітів сховища.
            </p>
          )}
          <dl>
            <div>
              <dt>Зайнято місця</dt>
              <dd>{bytes(s.bytes)}</dd>
            </div>
            <div>
              <dt>Читання</dt>
              <dd>{s.reads.toLocaleString('uk-UA')}</dd>
            </div>
            <div>
              <dt>Записи</dt>
              <dd>{s.writes.toLocaleString('uk-UA')}</dd>
            </div>
          </dl>
          <button
            className="button secondary"
            disabled={query.isFetching}
            onClick={() => void query.refetch()}
          >
            Оновити
          </button>
        </>
      )}
    </Data>
  )
}
