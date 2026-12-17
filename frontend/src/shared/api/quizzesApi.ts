import {
  queryOptions,
  useMutation,
  useQueryClient,
} from '@tanstack/react-query'
import {
  categoriesSchema,
  createdQuizSchema,
  quizDetailsSchema,
  quizListSchema,
  type CreateQuizRequest,
} from '../types/quiz'
import { get, post } from './httpClient'

export const categoriesQuery = queryOptions({
  queryKey: ['categories'],
  queryFn: async ({ signal }) =>
    categoriesSchema.parse(await get('/categories', signal)),
})

export const quizzesQuery = queryOptions({
  queryKey: ['quizzes', 'list'],
  queryFn: async ({ signal }) =>
    quizListSchema.parse(await get('/quizzes', signal)),
})

export function quizQuery(quizId: string) {
  return queryOptions({
    queryKey: ['quizzes', 'detail', quizId],
    queryFn: async ({ signal }) =>
      quizDetailsSchema.parse(
        await get(`/quizzes/${encodeURIComponent(quizId)}`, signal),
      ),
  })
}

export function useCreateQuiz() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: async (data: CreateQuizRequest) =>
      createdQuizSchema.parse(await post('/quizzes', data)),
    onSuccess: async () => {
      await Promise.all([
        client.invalidateQueries({ queryKey: quizzesQuery.queryKey }),
        client.invalidateQueries({ queryKey: categoriesQuery.queryKey }),
      ])
    },
  })
}
