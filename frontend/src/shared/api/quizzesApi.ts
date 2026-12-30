import {
  queryOptions,
  useMutation,
  useQueryClient,
} from '@tanstack/react-query'
import {
  categoriesSchema,
  quizCardSchema,
  quizListSchema,
  type QuizPage,
} from '../types/quiz'
import { get, request } from './httpClient'

export const categoriesQuery = queryOptions({
  queryKey: ['categories'],
  queryFn: async ({ signal }) =>
    categoriesSchema.parse(await get('/categories', signal)),
})

export function quizzesQuery(query: string, accountId: string | null) {
  const params = new URLSearchParams(query)
  params.set('page', params.get('page') ?? '1')
  params.set('pageSize', '12')
  return queryOptions({
    queryKey: ['quizzes', 'catalog', accountId, params.has('saved'), query],
    queryFn: async ({ signal }) =>
      quizListSchema.parse(await get('/quizzes?' + params, signal)),
  })
}

export function quizQuery(quizId: string, accountId: string | null) {
  return queryOptions({
    queryKey: ['quizzes', 'card', accountId, quizId],
    queryFn: async ({ signal }) =>
      quizCardSchema.parse(
        await get('/quizzes/' + encodeURIComponent(quizId), signal),
      ),
    gcTime: 0,
  })
}

export function useBookmark(
  accountId: string | null,
  id: string,
  toggleGuest: (id: string) => void,
) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: async (bookmarked: boolean) => {
      if (!accountId) return toggleGuest(id)
      await request('/quizzes/' + encodeURIComponent(id) + '/bookmark', {
        method: bookmarked ? 'PUT' : 'DELETE',
      })
    },
    onSuccess: async (_, bookmarked) => {
      if (!accountId) return
      // У звичайному каталозі змінюється лише позначка. У збережених змінюється й пагінація.
      client.setQueryData(
        quizQuery(id, accountId).queryKey,
        (card) => card && { ...card, bookmarked },
      )
      client.setQueriesData<QuizPage>(
        { queryKey: ['quizzes', 'catalog', accountId, false] },
        (page) => {
          if (!page?.items.some((q) => q.id === id)) return page
          return {
            ...page,
            items: page.items.map((q) =>
              q.id === id ? { ...q, bookmarked } : q,
            ),
          }
        },
      )
      await client.invalidateQueries({
        queryKey: ['quizzes', 'catalog', accountId, true],
      })
    },
    gcTime: 0,
  })
}
