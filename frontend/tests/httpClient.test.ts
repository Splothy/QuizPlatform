import { http, HttpResponse, delay } from 'msw'
import { expect, test, vi } from 'vitest'
import { get, post, request } from '../src/shared/api/httpClient'
import { server } from './api'

test('один CSRF на паралельні зміни, новий після зміни сеансу, порожня відповідь 204', async () => {
  let calls = 0
  const tokens: (string | null)[] = []
  server.use(
    http.get('*/api/auth/csrf', async () => {
      const token = String(++calls)
      await delay(20)
      return HttpResponse.json({ token })
    }),
    http.all('*/api/auth/logout', ({ request }) => {
      tokens.push(request.headers.get('X-CSRF-Token'))
      return new HttpResponse(null, { status: 204 })
    }),
    http.put('*/api/example', ({ request }) => {
      tokens.push(request.headers.get('X-CSRF-Token'))
      return HttpResponse.json({ ok: true })
    }),
  )
  const put = () => request('/example', { method: 'PUT', data: {} })
  await Promise.all([put(), put()])
  expect(await post('/auth/logout')).toBeUndefined()
  await put()
  expect(tokens).toEqual(['1', '1', '1', '2'])
})

test('помилка зміни не повторює POST і зберігає помилки полів', async () => {
  const errors = { 'questions[2].text': ['Вкажіть запитання.'] }
  const create = vi.fn(() =>
    HttpResponse.json(
      { title: 'Invalid', errors },
      { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
    ),
  )
  server.use(http.post('*/api/example', create))
  await expect(post('/example', {})).rejects.toMatchObject({
    status: 400,
    problem: { errors },
  })
  expect(create).toHaveBeenCalledTimes(1)
})

test('FormData зберігає multipart boundary, додаткові заголовки та cookie одного сайту', async () => {
  const data = new FormData()
  data.set('name', 'photo')
  server.use(
    http.post('*/api/media', ({ request }) =>
      HttpResponse.json({
        type: request.headers.get('Content-Type'),
        csrf: request.headers.get('X-CSRF-Token'),
        custom: request.headers.get('X-Quiz-Epoch'),
        credentials: request.credentials,
      }),
    ),
  )
  expect(
    await request('/media', {
      method: 'POST',
      data,
      headers: { 'X-Quiz-Epoch': '4' },
    }),
  ).toMatchObject({
    type: expect.stringContaining('multipart/form-data; boundary='),
    csrf: 'test-token',
    custom: '4',
    credentials: 'same-origin',
  })
})

test('429 з порожнім тілом передає час повтору', async () => {
  server.use(
    http.get(
      '*/api/example',
      () =>
        new HttpResponse(null, {
          status: 429,
          headers: { 'Retry-After': '30' },
        }),
    ),
  )
  await expect(get('/example')).rejects.toMatchObject({
    status: 429,
    retryAfter: '30',
  })
})

test('після помилки отримання токена наступна дія може повторити GET без дублювання запису', async () => {
  const write = vi.fn(() => new HttpResponse(null, { status: 204 }))
  server.use(
    http.get('*/api/auth/csrf', () => new HttpResponse(null, { status: 503 }), {
      once: true,
    }),
    http.delete('*/api/example', write),
  )
  await expect(request('/example', { method: 'DELETE' })).rejects.toMatchObject(
    { status: 503 },
  )
  expect(write).not.toHaveBeenCalled()
  await request('/example', { method: 'DELETE' })
  expect(write).toHaveBeenCalledTimes(1)
})

test('скасування запиту та вихід за межі /api не надсилають зміни', async () => {
  const write = vi.fn(() => new HttpResponse(null, { status: 204 }))
  server.use(http.post('*/api/example', write))
  const abort = new AbortController()
  abort.abort()
  await expect(
    request('/example', { method: 'POST', signal: abort.signal }),
  ).rejects.toMatchObject({ name: 'AbortError' })
  await expect(post('/../example')).rejects.toThrow('/api')
  expect(write).not.toHaveBeenCalled()
})
