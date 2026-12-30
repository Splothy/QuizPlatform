import { z } from 'zod'

const messages: Record<number, string> = {
  400: 'Перевірте введені дані або оновіть сторінку.',
  401: 'Потрібно увійти в акаунт.',
  403: 'Недостатньо прав або вхід ще не завершено.',
  404: 'Ресурс недоступний або не існує.',
  409: 'Конфлікт даних. Перевірте актуальний стан.',
  413: 'Завеликий файл або запит.',
  415: 'Непідтримуваний формат даних.',
  429: 'Забагато запитів. Трохи зачекайте.',
  503: 'Сервіс тимчасово недоступний.',
}

const problemSchema = z.object({
  epoch: z.int().positive().optional(),
  title: z.string().optional(),
  errors: z.record(z.string(), z.array(z.string())).optional(),
  error: z.string().optional(),
  continuation: z.string().optional(),
  requestId: z.string().optional(),
})

export class HttpError extends Error {
  constructor(
    readonly status: number,
    readonly problem: z.infer<typeof problemSchema> = {},
    readonly retryAfter: string | null = null,
  ) {
    super((messages[status] ?? 'Помилка сервера.') + ' (' + status + ')')
  }
}

const csrfSchema = z.object({ token: z.string().min(1) })
let csrf: Promise<string> | undefined

export function resetCsrf() {
  csrf = undefined
}

// Спільний запит для одночасних змін. Скасування одного запису не скасовує решту.
export function getCsrfToken() {
  if (!csrf) {
    const pending = get('/auth/csrf').then(
      (data) => csrfSchema.parse(data).token,
    )
    csrf = pending
    pending.catch(() => {
      if (csrf === pending) resetCsrf()
    })
  }
  return csrf
}

type Options = {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE' | 'PATCH'
  data?: unknown
  headers?: HeadersInit
  signal?: AbortSignal
}

export async function request(
  path: string,
  { method = 'GET', data, headers, signal }: Options = {},
): Promise<unknown> {
  const url = new URL('/api' + path, window.location.origin)
  if (!path.startsWith('/') || !url.pathname.startsWith('/api/')) {
    throw new Error('Очікується шлях відносно /api.')
  }

  const requestHeaders = new Headers(headers)
  const write = method !== 'GET'
  let body: BodyInit | undefined
  if (write) {
    signal?.throwIfAborted()
    const token = await getCsrfToken()
    signal?.throwIfAborted()
    requestHeaders.set('X-CSRF-Token', token)
    if (data instanceof FormData) body = data
    else if (data !== undefined) {
      requestHeaders.set('Content-Type', 'application/json')
      body = JSON.stringify(data)
    }
  }

  const response = await fetch(url, {
    method,
    headers: requestHeaders,
    signal,
    body,
    credentials: 'same-origin',
    redirect: 'error',
  })
  if (
    (write && path.startsWith('/auth/')) ||
    [400, 401, 403].includes(response.status)
  )
    resetCsrf()

  const text = await response.text()
  if (!response.ok) {
    let problem
    try {
      problem = problemSchema.safeParse(JSON.parse(text)).data
    } catch {
      // 401, 403 та помилки проксі можуть не містити JSON.
    }
    throw new HttpError(
      response.status,
      problem,
      response.headers.get('Retry-After'),
    )
  }
  if (!text) return undefined
  return JSON.parse(text) as unknown
}

export function get(path: string, signal?: AbortSignal) {
  return request(path, { signal })
}

export function post(path: string, data?: unknown) {
  return request(path, { method: 'POST', data })
}
