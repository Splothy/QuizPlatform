import { useQuery } from '@tanstack/react-query'
import { z } from 'zod'
import { get, HttpError } from '../../shared/api/httpClient'
import { useAccount } from '../account/useAccount'

export function useAdminQuery<T>(path: string, schema: z.ZodType<T>) {
  const { user } = useAccount()
  return useQuery({
    queryKey: ['admin', user.id, user.role, path],
    gcTime: 0,
    staleTime: 0,
    refetchOnWindowFocus: false,
    queryFn: async ({ signal }) =>
      schema.parse(await get('/admin/' + path, signal)),
  })
}

export function message(error: unknown) {
  if (error instanceof HttpError) return error.message
  if (error instanceof z.ZodError)
    return 'Дані сервера мають неочікуваний формат.'
  return 'Перевірте з’єднання з сервером.'
}
export function date(value: string) {
  return new Date(value).toLocaleString('uk-UA', {
    dateStyle: 'short',
    timeStyle: 'short',
  })
}
export function field(data: FormData, name: string) {
  return String(data.get(name) ?? '').trim()
}
export function blockInput(data: FormData) {
  const duration = field(data, 'duration')
  return {
    reason: field(data, 'reason'),
    includeQuizzes: data.has('includeQuizzes'),
    ...(duration === 'permanent'
      ? { permanent: true }
      : duration === 'until'
        ? { until: new Date(field(data, 'until')).toISOString() }
        : { days: Number(duration) }),
  }
}
