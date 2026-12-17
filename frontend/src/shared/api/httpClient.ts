const baseUrl = (
  import.meta.env.VITE_API_URL || 'http://localhost:5017'
).replace(/\/$/, '')

export class HttpError extends Error {
  readonly status: number

  constructor(status: number) {
    super(`Помилка сервера (${status})`)
    this.status = status
  }
}

export function get(path: string, signal: AbortSignal): Promise<unknown> {
  return request(path, { signal })
}

export function post(path: string, data: unknown): Promise<unknown> {
  return request(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(data),
  })
}

async function request(path: string, options: RequestInit): Promise<unknown> {
  const response = await fetch(baseUrl + path, options)
  if (!response.ok) throw new HttpError(response.status)
  return response.json()
}
