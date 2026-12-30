import { lazy, Suspense, useState, type ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router'
import { z } from 'zod'
import { get, post } from '../../shared/api/httpClient'
import Pagination from '../../shared/components/Pagination'
import RequestError from '../../shared/components/RequestError'
import { pageTitle } from '../../shared/brand'
import { useAccount } from './useAccount'

const AttemptHistory = lazy(() => import('../statistics/AttemptHistory'))
const result = z.object({
  participantId: z.guid(),
  quizTitle: z.string().nullish(),
  variant: z.int(),
  completed: z.int(),
  points: z.number(),
  maximum: z.number(),
  bestAt: z.string().nullable(),
})
const notice = z.object({
  id: z.guid(),
  message: z.string(),
  createdAt: z.string(),
  readAt: z.string().nullable(),
  target: z
    .object({
      quizId: z.guid(),
      destination: z.enum(['library', 'trash', 'public']),
    })
    .nullish(),
})
const date = new Intl.DateTimeFormat('uk-UA', {
  dateStyle: 'medium',
  timeStyle: 'short',
})
const size = 10

function AccountList<T>({
  title,
  path,
  schema,
  empty,
  render,
  action,
}: {
  title: string
  path: string
  schema: z.ZodType<T>
  empty: string
  render: (row: T) => ReactNode
  action?: ReactNode
}) {
  const { user } = useAccount()
  const [page, setPage] = useState(1)
  const query = useQuery({
    queryKey: [path, user.id, 'list', page],
    queryFn: async ({ signal }) =>
      z
        .object({ items: z.array(schema), total: z.int().nonnegative() })
        .parse(
          await get('/' + path + '?page=' + page + '&pageSize=' + size, signal),
        ),
    gcTime: 0,
    refetchOnWindowFocus: false,
  })
  return (
    <>
      <title>{pageTitle(title)}</title>
      <div className="account-actions">
        <h1>{title}</h1>
        {action}
      </div>
      {query.isPending ? (
        <p role="status">Завантаження…</p>
      ) : query.isError ? (
        <RequestError
          error={query.error}
          onRetry={() => void query.refetch()}
        />
      ) : (
        <>
          {query.data.items.length ? (
            <ul className="account-list">{query.data.items.map(render)}</ul>
          ) : (
            <p className="account-empty">
              {page === 1 ? empty : 'На цій сторінці немає записів.'}
            </p>
          )}
          <Pagination
            page={page}
            pages={Math.ceil(query.data.total / size)}
            onChange={setPage}
            label={title}
          />
        </>
      )}
    </>
  )
}
export function History() {
  const { user } = useAccount()
  const [opened, setOpened] = useState<string>()
  return (
    <AccountList
      title="Історія проходжень"
      path="attempts/mine"
      schema={result}
      empty="Тут з’являться твої завершені проходження."
      render={(item) => (
        <li key={item.participantId} className="history-item">
          <div>
            <strong>{item.quizTitle ?? 'Квіз'}</strong>
            <p>
              Варіант {item.variant} · Спроб {item.completed}
            </p>
          </div>
          <div>
            {item.maximum > 0 ? (
              <strong>
                Найкращий результат {item.points} / {item.maximum}
              </strong>
            ) : (
              'Опитування'
            )}
            {item.bestAt && <p>{date.format(new Date(item.bestAt))}</p>}
          </div>
          <button
            className="button secondary"
            aria-expanded={opened === item.participantId}
            onClick={() =>
              setOpened(
                opened === item.participantId ? undefined : item.participantId,
              )
            }
          >
            {opened === item.participantId ? 'Згорнути' : 'Усі спроби'}
          </button>
          {opened === item.participantId && (
            <div className="history-rows">
              <Suspense fallback="Завантаження…">
                <AttemptHistory
                  participantId={item.participantId}
                  user={user.id}
                  bestAt={item.bestAt}
                />
              </Suspense>
            </div>
          )}
        </li>
      )}
    />
  )
}
function destination(target: z.infer<typeof notice>['target']) {
  if (!target) return null
  if (target.destination === 'public')
    return { url: '/quizzes/' + target.quizId, label: 'Відкрити квіз' }
  const trash = target.destination === 'trash'
  return {
    url:
      (trash ? '/account/trash' : '/account/quizzes') +
      '?quizId=' +
      target.quizId,
    label: trash ? 'Показати в кошику' : 'Показати в бібліотеці',
  }
}
export function Notifications() {
  const navigate = useNavigate()
  const { user } = useAccount()
  const client = useQueryClient()
  const read = useMutation({
    mutationFn: (n: z.infer<typeof notice>) =>
      post('/notifications/' + n.id + '/read'),
    gcTime: 0,
    onSuccess: async (_, n) => {
      // Швидке повернення може залишити список змонтованим до зміни маршруту.
      const list = { queryKey: ['notifications', user.id, 'list'] }
      await client.cancelQueries(list)
      const readAt = new Date().toISOString()
      client.setQueriesData<{ items: z.infer<typeof notice>[]; total: number }>(
        list,
        (page) =>
          page && {
            ...page,
            items: page.items.map((item) =>
              item.id === n.id ? { ...item, readAt } : item,
            ),
          },
      )
      await client.invalidateQueries({
        queryKey: ['notifications', user.id],
        refetchType: n.target ? 'none' : 'active',
      })
    },
  })
  return (
    <>
      {read.isError && (
        <p role="alert">
          Не вдалося позначити сповіщення прочитаним. Спробуй ще раз.
        </p>
      )}
      <AccountList
        title="Сповіщення"
        path="notifications"
        schema={notice}
        empty="Нових сповіщень немає."
        render={(n) => {
          const link = destination(n.target)
          const content = (
            <span>
              {n.message}
              <time dateTime={n.createdAt}>
                {date.format(new Date(n.createdAt))}
              </time>
            </span>
          )
          return (
            <li key={n.id}>
              {n.readAt ? (
                <div className="read-notice">
                  {content}
                  {link && <Link to={link.url}>{link.label}</Link>}
                </div>
              ) : (
                <button
                  className="unread"
                  disabled={read.isPending}
                  onClick={() =>
                    read.mutate(n, {
                      onSuccess: () => {
                        if (link) void navigate(link.url)
                      },
                    })
                  }
                >
                  {content}
                  <span>{link?.label ?? 'Позначити прочитаним'}</span>
                </button>
              )}
            </li>
          )
        }}
      />
    </>
  )
}
