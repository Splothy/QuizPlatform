import { useState, type ReactNode } from 'react'
import {
  useMutation,
  useQueryClient,
  type UseQueryResult,
} from '@tanstack/react-query'
import { useOutletContext, useSearchParams } from 'react-router'
import { z } from 'zod'
import Dialog from '../../shared/components/Dialog'
import Pagination from '../../shared/components/Pagination'
import { request } from '../../shared/api/httpClient'
import { message, useAdminQuery } from './adminApi'

export function Data<T>({
  query,
  children,
}: {
  query: UseQueryResult<T>
  children: (data: T) => ReactNode
}) {
  if (query.isError)
    return (
      <div role="alert">
        {message(query.error)}{' '}
        <button
          className="button secondary"
          onClick={() => void query.refetch()}
        >
          Повторити
        </button>
      </div>
    )
  if (!query.isSuccess) return <p role="status">Завантаження…</p>
  return children(query.data)
}
type ListProps<T> = {
  path: string
  schema: z.ZodType<T>
  search?: string
  filters?: Record<string, Record<string, string>>
  ids?: string[]
  children: (row: T) => ReactNode
  actions?: ReactNode
}
export function List<T extends { id: string | number }>({
  path,
  schema,
  search,
  filters = {},
  ids = [],
  children,
  actions,
}: ListProps<T>) {
  const [params, setParams] = useSearchParams()
  const page = z.coerce
    .number()
    .int()
    .min(1)
    .max(1000000)
    .catch(1)
    .parse(params.get('page'))
  const query = new URLSearchParams({
    page: String(page),
    pageSize: '15',
    descending: 'true',
  })
  const term = search ? params.get('search')?.trim().slice(0, 255) : ''
  if (term) query.set('search', term)
  for (const [key, choices] of Object.entries(filters)) {
    const val = params.get(key)
    if (val && Object.hasOwn(choices, val)) query.set(key, val)
  }
  for (const id of ids) {
    const val = z.guid().safeParse(params.get(id))
    if (val.success) query.set(id, val.data)
  }
  const result = useAdminQuery(
    path + '?' + query,
    z.object({
      items: z.array(schema),
      total: z.int(),
      pageNumber: z.int(),
      pageSize: z.int().positive(),
    }),
  )
  function update(key: string, value: string) {
    const next = new URLSearchParams(params)
    next.delete('page')
    if (value) next.set(key, value)
    else next.delete(key)
    setParams(next)
  }
  return (
    <>
      <div className="adm-tools">
        {search && (
          <form
            key={term}
            role="search"
            onSubmit={(e) => {
              e.preventDefault()
              update(
                'search',
                String(new FormData(e.currentTarget).get('q')).trim(),
              )
            }}
          >
            <input
              name="q"
              type="search"
              maxLength={255}
              defaultValue={term}
              aria-label={search}
              placeholder={search}
            />
            <button className="button secondary">Знайти</button>
          </form>
        )}
        {Object.entries(filters).map(([key, choices]) => (
          <select
            key={key}
            aria-label={choices['']}
            value={query.get(key) ?? ''}
            onChange={(e) => update(key, e.target.value)}
          >
            {Object.entries(choices).map(([v, label]) => (
              <option key={v} value={v}>
                {label}
              </option>
            ))}
          </select>
        ))}
        {params.size > 0 && (
          <button onClick={() => setParams({})}>Скинути фільтри</button>
        )}
        {actions}
      </div>
      {ids.map(
        (key) =>
          query.has(key) && (
            <small key={key}>
              {key === 'actorId'
                ? 'Виконавець'
                : key === 'ownerId'
                  ? 'Автор'
                  : 'Об’єкт'}{' '}
              · {query.get(key)}
            </small>
          ),
      )}
      <Data query={result}>
        {(data) => (
          <>
            <div className="adm-total">
              <span role="status">Знайдено · {data.total}</span>
              <button
                disabled={result.isFetching}
                onClick={() => void result.refetch()}
              >
                Оновити
              </button>
            </div>
            {data.items.length ? (
              <ul className="adm-list">
                {data.items.map((row) => (
                  <li key={row.id}>{children(row)}</li>
                ))}
              </ul>
            ) : (
              <p>Записів на цій сторінці немає.</p>
            )}
            <Pagination
              page={data.pageNumber}
              pages={Math.ceil(data.total / data.pageSize)}
              onChange={(p) => update('page', String(p))}
              label="Сторінки списку"
            />
          </>
        )}
      </Data>
    </>
  )
}

type ActionProps = {
  title: string
  close: () => void
  children: ReactNode
  submit?: string
  disabled?: boolean
  build: (data: FormData) => {
    path: string
    method?: 'DELETE' | 'POST' | 'PUT'
    data?: unknown
  }
}
export function Action({
  title,
  close,
  children,
  submit = 'Зберегти',
  disabled,
  build,
}: ActionProps) {
  const client = useQueryClient()
  const { notify } = useOutletContext<{ notify: (message: string) => void }>()
  const mutation = useMutation({
    gcTime: 0,
    mutationFn: async (form: FormData) => {
      const { path, method = 'POST', data } = build(form)
      await request(path, { method, data })
      return path
    },
    onSuccess: async (path) => {
      if (path === '/admin/users') {
        notify(
          'Запрошення надіслано. Акаунт з’явиться після підтвердження пошти.',
        )
      } else {
        const keys = ['admin']
        if (path.startsWith('/admin/avatars')) keys.push('avatars')
        else {
          if (
            path.startsWith('/category-writes') ||
            path.startsWith('/admin/category-proposals/')
          )
            keys.push('categories')
          keys.push('quizzes', 'publication', 'drafts')
        }
        await client.invalidateQueries({
          predicate: (q) => keys.includes(String(q.queryKey[0])),
        })
        notify('Зміни збережено.')
      }
      close()
    },
  })
  function dismiss() {
    if (!mutation.isPending) close()
  }
  return (
    <Dialog title={title} onDismiss={dismiss}>
      <form
        className="dialog-form adm-form"
        onSubmit={(event) => {
          event.preventDefault()
          if (!mutation.isPending && !disabled)
            mutation.mutate(new FormData(event.currentTarget))
        }}
      >
        <fieldset disabled={mutation.isPending}>{children}</fieldset>
        {mutation.isError && <p role="alert">{message(mutation.error)}</p>}
        <div className="adm-buttons">
          <button
            className="button primary"
            disabled={disabled || mutation.isPending}
          >
            {mutation.isPending ? 'Збереження…' : submit}
          </button>
          <button
            type="button"
            className="button secondary"
            onClick={dismiss}
            disabled={mutation.isPending}
          >
            Скасувати
          </button>
        </div>
      </form>
    </Dialog>
  )
}

export function Reason() {
  return (
    <label>
      Причина
      <textarea name="reason" required maxLength={1000} rows={3} />
    </label>
  )
}
export function BlockFields() {
  const [duration, setDuration] = useState('1')
  return (
    <>
      <label>
        Термін блокування
        <select
          name="duration"
          value={duration}
          onChange={(e) => setDuration(e.target.value)}
        >
          {[1, 3, 7, 14, 30].map((n) => (
            <option value={n} key={n}>
              {n} дн.
            </option>
          ))}
          <option value="until">До дати</option>
          <option value="permanent">Безстроково</option>
        </select>
      </label>
      {duration === 'until' && (
        <label>
          До якого часу
          <input type="datetime-local" name="until" required />
        </label>
      )}
      <label>
        <input type="checkbox" name="includeQuizzes" /> Також заблокувати квізи
      </label>
    </>
  )
}
