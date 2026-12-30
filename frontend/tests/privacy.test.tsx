import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { renderApp } from './app'
import { details, server } from './api'
import { publicPage } from '../src/app/useWebAnalytics'
import { policyVersion } from '../src/app/usePreferences'

const consent = 'preferences.consent'
const id = '00000000-0000-4000-8000-000000000999'
function choice(analytics: boolean, version = policyVersion) {
  localStorage.setItem(
    consent,
    JSON.stringify({ version, functional: true, analytics }),
  )
}

test('дозволяє лише поточну публічну сторінку без параметрів, фрагмента і сторонніх полів', () => {
  const event = {
    type: 'pageview',
    url: location.origin + '/?search=private#token',
    secret: 'private',
  } as const
  expect(publicPage(event)).toBeNull()
  choice(true, 1)
  expect(publicPage(event)).toBeNull()
  choice(true)
  expect(publicPage(event)).toEqual({
    type: 'pageview',
    url: location.origin + '/',
  })
  for (const url of [
    'https://example.test/',
    '/privacy',
    '/quizzes/' + id,
    '/join#invite',
    '/login',
    '/auth/google',
    '/invitation',
    '/account',
    '/attempts/abc/result',
    '/admin',
    '/live/' + id,
    '/missing',
  ]) {
    expect(publicPage({ type: 'pageview', url })).toBeNull()
  }
  expect(publicPage({ type: 'event', url: '/' })).toBeNull()
  choice(false)
  expect(publicPage(event)).toBeNull()
  localStorage.setItem(consent, 'bad')
  expect(publicPage(event)).toBeNull()
})

test('зміна версії вимагає нового вибору й дозволяє залишити гостьові закладки', async () => {
  choice(true, 1)
  localStorage.setItem('quizzes.bookmarks', JSON.stringify([id]))
  const user = userEvent.setup()
  renderApp('/cookies')
  await screen.findByRole('heading', { name: 'Політика cookie' })
  await user.click(screen.getByText('Налаштувати'))
  const modal = within(screen.getByRole('dialog'))
  expect(modal.getByRole('switch', { name: /аналітику/ })).not.toBeChecked()
  await user.click(modal.getByRole('switch', { name: /тему/ }))
  await user.click(modal.getByText('Зберегти вибір'))
  expect(localStorage.getItem('quizzes.bookmarks')).toContain(id)
  expect(localStorage.getItem(consent)).toContain('"analytics":false')
})

test('окрема згода на аналітику не зберігає тему, відкликання в іншій вкладці скидає відкритий діалог', async () => {
  const user = userEvent.setup()
  renderApp('/cookies')
  await user.click(await screen.findByText('Керувати cookie'))
  await user.click(screen.getByRole('switch', { name: /аналітику/ }))
  await user.click(screen.getByText('Зберегти вибір'))
  expect(JSON.parse(localStorage.getItem(consent) ?? 'null')).toEqual({
    version: policyVersion,
    functional: false,
    analytics: true,
  })
  expect(localStorage.getItem('preferences.theme')).toBeNull()
  await user.click(screen.getByText('Змінити дозволи'))
  expect(screen.getByRole('switch', { name: /аналітику/ })).toBeChecked()
  act(() => {
    localStorage.clear()
    window.dispatchEvent(new StorageEvent('storage', { key: null }))
  })
  expect(screen.getByRole('switch', { name: /аналітику/ })).not.toBeChecked()
  expect(document.querySelector('script[src*="insights"]')).toBeNull()
})

test('публічні правила доступні гостям через посилання внизу сторінки', async () => {
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
  )
  const user = userEvent.setup()
  renderApp('/')
  const footer = within(
    await screen.findByRole('navigation', { name: 'Правила Quiboo' }),
  )
  for (const name of [
    'Політика конфіденційності',
    'Політика cookie',
    'Умови використання',
  ]) {
    await user.click(footer.getByText(name))
    expect(await screen.findByRole('heading', { name })).toBeVisible()
  }
})

test('сповіщення відкриває публічний квіз після успішного запису, повторний перехід не викликає POST', async () => {
  let read = false
  const mark = vi.fn(() => {
    if (!read) return new HttpResponse(null, { status: 503 })
    return new HttpResponse(null, { status: 204 })
  })
  server.use(
    http.get('*/api/quizzes/' + id, () =>
      HttpResponse.json({ ...details, id }),
    ),
    http.get('*/api/notifications', () =>
      HttpResponse.json({
        items: [
          {
            id,
            message: 'Перевірено',
            readAt: read ? '2026-01-01T02:00:00Z' : null,
            createdAt: '2026-01-01T01:00:00Z',
            target: { destination: 'public', quizId: id },
          },
        ],
        total: 1,
      }),
    ),
    http.post('*/api/notifications/' + id + '/read', mark),
  )
  const { router } = renderApp('/account/notifications')
  fireEvent.click(await screen.findByText('Відкрити квіз'))
  expect(await screen.findByRole('alert')).toHaveTextContent(
    'Не вдалося позначити',
  )
  expect(router.state.location.pathname).toBe('/account/notifications')
  read = true
  fireEvent.click(screen.getByText('Відкрити квіз'))
  await waitFor(() =>
    expect(router.state.location.pathname).toBe('/quizzes/' + id),
  )
  await act(() => router.navigate('/account/notifications'))
  const link = await screen.findByRole('link', { name: 'Відкрити квіз' })
  expect(link).toHaveAttribute('href', '/quizzes/' + id)
  expect(mark).toHaveBeenCalledTimes(2)
})
test('невдалий запис відмови не відновлює попередню згоду на аналітику', async () => {
  choice(true)
  const user = userEvent.setup()
  renderApp('/cookies')
  await user.click(await screen.findByText('Керувати cookie'))
  const write = vi
    .spyOn(Storage.prototype, 'setItem')
    .mockImplementation(() => {
      throw new DOMException('full', 'QuotaExceededError')
    })
  try {
    await user.click(
      within(screen.getByRole('dialog')).getByText('Тільки необхідні'),
    )
    expect(screen.getByText(/Браузер не зберіг вибір/)).toBeVisible()
    expect(localStorage.getItem(consent)).toBeNull()
    expect(publicPage({ type: 'pageview', url: '/' })).toBeNull()
  } finally {
    write.mockRestore()
  }
})
