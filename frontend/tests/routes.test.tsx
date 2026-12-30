import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { test, expect, vi } from 'vitest'
import { renderApp } from './app'
import { account, server } from './api'
import { safeRedirect } from '../src/shared/utils/safeRedirect'

test.each([401, 403])(
  'незавершений сеанс %i не дає завантажити приватну чернетку',
  async (status) => {
    const draft = vi.fn(() => new HttpResponse(null, { status: 404 }))
    server.use(
      http.get('*/api/auth/session', () => new HttpResponse(null, { status })),
      http.get('*/api/quizzes/react/draft', draft),
    )
    const { router } = renderApp('/drafts/react/play')
    await screen.findByRole('heading', { name: 'Вхід' })
    expect(
      new URLSearchParams(router.state.location.search).get('redirectTo'),
    ).toBe('/drafts/react/play')
    expect(draft).not.toHaveBeenCalled()
  },
)

test('після входу повертає до форми, після виходу очищає дані', async () => {
  let active = false
  const user = userEvent.setup()
  server.use(
    http.get('*/api/auth/session', () =>
      active
        ? HttpResponse.json(account)
        : new HttpResponse(null, { status: 401 }),
    ),
    http.post('*/api/auth/login', () => {
      active = true
      return HttpResponse.json({ next: 'authenticated' })
    }),
    http.post('*/api/auth/logout', () => {
      active = false
      return new HttpResponse(null, { status: 204 })
    }),
  )
  const { client, router } = renderApp('/quizzes/new')
  await user.type(
    await screen.findByLabelText('Електронна пошта'),
    'user@example.test',
  )
  await user.type(screen.getByLabelText('Пароль'), 'some password')
  await user.click(screen.getByRole('button', { name: 'Увійти' }))
  expect(await screen.findByLabelText('Назва квізу')).toBeVisible()
  client.setQueryData(['drafts', 'private'], { id: 1 })
  await user.click(await screen.findByRole('button', { name: 'Вийти' }))
  await waitFor(() => expect(router.state.location.pathname).toBe('/'))
  expect(client.getQueryData(['drafts', 'private'])).toBeUndefined()
  expect(
    screen.queryByRole('button', { name: 'Вийти' }),
  ).not.toBeInTheDocument()
})

test('помилка сервера не прирівнюється до відсутності входу', async () => {
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 503 }),
    ),
  )
  renderApp('/quizzes/new')
  expect(await screen.findByRole('alert')).toHaveTextContent('503')
  expect(screen.queryByLabelText('Пароль')).not.toBeInTheDocument()
})

test('після входу дозволені тільки внутрішні маршрути', () => {
  expect(safeRedirect('/quizzes/new?from=home')).toBe('/quizzes/new?from=home')
  for (const url of [
    null,
    'https://example.org',
    '//example.org',
    '/\\example.org',
    '/\t/example.org',
    '/api/auth/me',
    '/login',
    '/x/..//example.org',
  ])
    expect(safeRedirect(url)).toBe('/')
})

test('до другого фактора немає доступу, після підтвердження вхід веде на головну', async () => {
  let active = false
  const user = userEvent.setup()
  server.use(
    http.get('*/api/auth/session', () =>
      active
        ? HttpResponse.json(account)
        : new HttpResponse(null, { status: 401 }),
    ),
    http.post('*/api/auth/login', () => HttpResponse.json({ next: '2fa' })),
    http.post('*/api/auth/2fa', async ({ request }) => {
      const data = await request.json()
      active =
        JSON.stringify(data) ===
        JSON.stringify({ code: '123456', recovery: false })
      return active
        ? HttpResponse.json({ next: 'authenticated' })
        : new HttpResponse(null, { status: 401 })
    }),
  )
  const { router } = renderApp('/login?redirectTo=//another.example')
  await user.type(
    await screen.findByLabelText('Електронна пошта'),
    'user@example.test',
  )
  await user.type(screen.getByLabelText('Пароль'), 'some password')
  await user.click(screen.getByRole('button', { name: 'Увійти' }))
  const code = await screen.findByLabelText(/Код Authenticator/)
  expect(router.state.location.pathname).toBe('/login')
  await user.type(code, '123456')
  await user.click(screen.getByRole('button', { name: 'Увійти' }))
  expect(await screen.findByRole('button', { name: 'Вийти' })).toBeVisible()
  expect(router.state.location.pathname).toBe('/')
})
