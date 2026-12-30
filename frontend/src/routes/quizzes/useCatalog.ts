import { useRef } from 'react'
import { useLocation, useNavigate } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { categoriesQuery, quizzesQuery } from '../../shared/api/quizzesApi'
import { sessionQuery } from '../../shared/api/accountApi'
import { useGuestPreferences } from '../../app/usePreferences'

export type Filters = {
  ids: string[]
  min: number | null
  max: number | null
  untimed: boolean
}

function positive(value: string | null, max = 2147483647) {
  const n = Number(value)
  return Number.isInteger(n) && n > 0 && n <= max ? n : null
}

function parse(search: string) {
  const params = new URLSearchParams(search)
  const untimed = params.get('untimed') === 'true'
  const min = untimed ? null : positive(params.get('minMinutes'))
  const max = untimed ? null : positive(params.get('maxMinutes'))
  return {
    saved: params.get('saved') === 'true',
    term: (params.get('search') ?? '').trim().slice(0, 255),
    page: positive(params.get('page'), 1000000) ?? 1,
    filters: {
      ids: [...new Set(params.getAll('categoryId'))],
      min,
      max: min && max && min > max ? null : max,
      untimed,
    },
  }
}

function serialize({ saved, term, page, filters }: ReturnType<typeof parse>) {
  const params = new URLSearchParams()
  if (saved) params.set('saved', 'true')
  if (term) params.set('search', term)
  for (const id of filters.ids) params.append('categoryId', id)
  if (filters.untimed) params.set('untimed', 'true')
  if (filters.min) params.set('minMinutes', String(filters.min))
  if (filters.max) params.set('maxMinutes', String(filters.max))
  if (page > 1) params.set('page', String(page))
  return params.toString()
}

export function useCatalog() {
  const location = useLocation()
  const navigate = useNavigate()
  const { bookmarks } = useGuestPreferences()
  const session = useQuery({ ...sessionQuery, staleTime: 60000 })
  const accountId = session.data?.id ?? null
  const { saved, term, page, filters } = parse(location.search)
  const categories = useQuery(categoriesQuery)
  const selected = categories.data?.filter((c) => filters.ids.includes(c.id))
  const ready = !filters.ids.length || !!selected
  const current = { ...filters, ids: selected?.map((c) => c.id) ?? filters.ids }
  const query = serialize({ saved, term, page, filters: current })
  const apiParams = new URLSearchParams(query)
  const emptyBookmarks = saved && session.data === null && !bookmarks.length
  if (saved && !accountId) {
    apiParams.delete('saved')
    for (const id of bookmarks) apiParams.append('quizId', id)
  }
  const quizzes = useQuery({
    ...quizzesQuery(apiParams.toString(), accountId),
    enabled: ready && !emptyBookmarks && session.isSuccess,
  })
  const inputRef = useRef<HTMLInputElement>(null)

  function change(
    next: Filters,
    nextPage = 1,
    text = inputRef.current?.value.trim() ?? term,
    onlySaved = saved,
  ) {
    const params = serialize({
      saved: onlySaved,
      term: text,
      page: nextPage,
      filters: next,
    })
    void navigate(
      { pathname: '/', search: params, hash: '#catalog' },
      { preventScrollReset: true },
    )
  }

  return {
    search: { term, query, inputRef },
    accountId,
    session,
    saved,
    emptyBookmarks: emptyBookmarks && !session.isPending,
    toggleSaved: () => change(current, 1, undefined, !saved),
    categories,
    quizzes,
    filters: current,
    selected: selected ?? [],
    filtered: !!(
      term ||
      current.ids.length ||
      current.min ||
      current.max ||
      current.untimed ||
      page > 1
    ),
    reset: () => change(parse('').filters, 1, ''),
    apply: (next: Filters) => change(next),
    goToPage: (next: number) => change(current, next, term),
  }
}
