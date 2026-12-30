import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { test, expect } from 'vitest'
import { renderApp } from './app'
import { details, page, quizzes, server } from './api'

test('каталог відновлює теми, пошук і хвилини з URL та повертається з картки', async () => {
  const user = userEvent.setup()
  const requests: URLSearchParams[] = []
  server.use(
    http.get('*/api/quizzes', ({ request }) => {
      requests.push(new URL(request.url).searchParams)
      return HttpResponse.json(
        page([{ ...quizzes[0], categoryIds: ['web', 'geo'] }]),
      )
    }),
  )
  const { router } = renderApp(
    '/?categoryId=web&categoryId=geo&categoryId=web&minMinutes=2&maxMinutes=9&search=React&page=2#catalog',
  )
  await screen.findByText('Основи React')
  const params = requests.at(-1)
  expect(params?.getAll('categoryId')).toEqual(['web', 'geo'])
  expect(params?.get('minMinutes')).toBe('2')
  expect(params?.get('maxMinutes')).toBe('9')
  expect(params?.get('page')).toBe('2')
  expect(params?.get('pageSize')).toBe('12')
  expect(screen.getByRole('searchbox')).toHaveValue('React')
  expect(screen.getByText('Веброзробка · Географія')).toBeVisible()
  await user.click(screen.getByText('Основи React'))
  await user.click(await screen.findByRole('link', { name: 'До каталогу' }))
  expect(screen.getByRole('searchbox')).toHaveValue('React')
  await user.click(screen.getByRole('button', { name: 'Фільтри' }))
  const form = within(screen.getByRole('dialog'))
  await user.clear(form.getByLabelText('До'))
  await user.type(form.getByLabelText('До'), '1')
  await user.click(form.getByText('Застосувати'))
  expect(form.getByRole('alert')).toBeVisible()
  await user.click(form.getByLabelText('Лише без таймера'))
  await user.click(form.getByText('Застосувати'))
  await waitFor(() => expect(requests.at(-1)?.get('untimed')).toBe('true'))
  expect(requests.at(-1)?.has('minMinutes')).toBe(false)
  expect(requests.at(-1)?.has('maxMinutes')).toBe(false)
  expect(requests.at(-1)?.get('page')).toBe('1')
  expect(router.state.location.search).not.toContain('page')
})

test('гість погоджує закладки окремо від аналітики й може відкликати згоду', async () => {
  const user = userEvent.setup()
  const id = '00000000-0000-4000-8000-000000000001'
  const requests: URLSearchParams[] = []
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
    http.get('*/api/quizzes', ({ request }) => {
      requests.push(new URL(request.url).searchParams)
      return HttpResponse.json(page([{ ...quizzes[0], id }]))
    }),
  )
  renderApp()
  const bookmark = await screen.findByRole('button', {
    name: /Додати в закладки/,
  })
  await user.click(bookmark)
  expect(localStorage.getItem('quizzes.bookmarks')).toBeNull()
  await user.click(screen.getByText('Дозволити й зберегти'))
  await waitFor(() => expect(bookmark).toHaveAttribute('aria-pressed', 'true'))
  expect(localStorage.getItem('quizzes.bookmarks')).toBe(JSON.stringify([id]))
  expect(localStorage.getItem('preferences.consent')).toContain(
    '"analytics":false',
  )
  await user.click(screen.getByRole('button', { name: 'Збережені квізи' }))
  await waitFor(() => expect(requests.at(-1)?.getAll('quizId')).toEqual([id]))
  expect(requests.at(-1)?.has('saved')).toBe(false)
  await user.click(screen.getByText('Налаштування cookie'))
  await user.click(screen.getByText('Тільки необхідні'))
  expect(localStorage.getItem('quizzes.bookmarks')).toBeNull()
  expect(await screen.findByText('Ще немає закладок')).toBeVisible()
})

test('гостьова картка не запитує рейтинг, не створює спробу й не показує скарги', async () => {
  let privateRequests = 0
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
    http.get('*/api/quizzes/react/leaderboard', () => {
      privateRequests++
      return HttpResponse.json(page([]))
    }),
    http.post('*/api/quizzes/react/attempts', () => {
      privateRequests++
      return HttpResponse.json({})
    }),
  )
  renderApp('/quizzes/react')
  await screen.findByText('Залишилося спроб')
  expect(screen.queryByText('Поскаржитися')).not.toBeInTheDocument()
  expect(
    screen.getByRole('link', { name: 'Увійти для копіювання' }),
  ).toHaveAttribute('href', '/login?redirectTo=%2Fquizzes%2Freact')
  expect(privateRequests).toBe(0)
})

test('акаунт зберігає через API без localStorage й отримує тільки власні закладки', async () => {
  let saved = false
  const calls: string[] = []
  const user = userEvent.setup()
  server.use(
    http.get('*/api/quizzes', ({ request }) => {
      const only = new URL(request.url).searchParams.has('saved')
      return HttpResponse.json(
        page(only && !saved ? [] : [{ ...quizzes[0], bookmarked: saved }]),
      )
    }),
    http.all('*/api/quizzes/react/bookmark', ({ request }) => {
      calls.push(request.method + ' ' + request.headers.get('X-CSRF-Token'))
      saved = request.method === 'PUT'
      return new HttpResponse(null, { status: 204 })
    }),
  )
  renderApp()
  await user.click(
    await screen.findByRole('button', { name: /Додати в закладки/ }),
  )
  await screen.findByRole('button', { name: /Вилучити із закладок/ })
  await user.click(screen.getByRole('button', { name: 'Збережені квізи' }))
  await user.click(
    await screen.findByRole('button', { name: /Вилучити із закладок/ }),
  )
  expect(await screen.findByText('Немає доступних закладок')).toBeVisible()
  expect(calls).toEqual(['PUT test-token', 'DELETE test-token'])
  expect(localStorage.getItem('quizzes.bookmarks')).toBeNull()
})

test('рейтинг відображає відсотки та середній час, копія містить лише вибрані питання', async () => {
  const user = userEvent.setup()
  let payload: unknown
  server.use(
    http.get('*/api/quizzes/react/leaderboard', () =>
      HttpResponse.json({
        items: [
          {
            place: 1,
            name: 'Назар',
            points: 850,
            maximum: 1000,
            percent: 85,
            averageMs: 2350,
          },
        ],
        pageSize: 10,
        total: 1,
        pageNumber: 1,
      }),
    ),
    http.get('*/api/quizzes/react/duplicate-preview', () =>
      HttpResponse.json({
        versionId: 'published',
        limit: 1,
        questions: [
          { id: 'one', text: 'Перше', image: null },
          { id: 'two', text: 'Друге', image: null },
        ],
      }),
    ),
    http.post('*/api/quizzes/react/duplicate', async ({ request }) => {
      payload = await request.json()
      return HttpResponse.json({ id: 'draft' }, { status: 201 })
    }),
  )
  renderApp('/quizzes/react')
  await screen.findByText('Назар')
  expect(
    screen.getByRole('heading', { name: 'Рейтинг за 7 днів' }),
  ).toBeVisible()
  expect(screen.getByText('85%')).toBeVisible()
  expect(screen.getByText('2,35 с')).toBeVisible()
  await user.click(screen.getByText('Копіювати квіз'))
  const copy = await screen.findByText('Створити копію')
  expect(copy).toBeDisabled()
  await user.click(screen.getByLabelText(/Друге/))
  expect(screen.getByLabelText(/Перше/)).toBeDisabled()
  await user.click(copy)
  await screen.findByText(/Приватну чернетку збережено/)
  expect(payload).toEqual({ versionId: 'published', questionIds: ['two'] })
})

test('порожній рейтинг пояснює строк видимості результатів', async () => {
  renderApp('/quizzes/react')
  expect(
    await screen.findByText(
      'За останні 7 днів немає результатів зареєстрованих гравців.',
    ),
  ).toBeVisible()
})

test('скарга вимагає пояснення для іншої причини та повідомляє про активну заявку', async () => {
  const user = userEvent.setup()
  const reports: unknown[] = []
  server.use(
    http.post('*/api/reports', async ({ request }) => {
      reports.push(await request.json())
      return new HttpResponse(null, { status: 409 })
    }),
  )
  renderApp('/quizzes/react')
  await user.click(await screen.findByText('Поскаржитися'))
  await user.selectOptions(screen.getByRole('combobox'), 'other')
  await user.click(screen.getByText('Надіслати скаргу'))
  expect(await screen.findByText('Додай коротке пояснення.')).toBeVisible()
  await user.type(screen.getByRole('textbox'), ' Уточнення ')
  await user.click(screen.getByText('Надіслати скаргу'))
  await screen.findByText(/уже на розгляді/)
  expect(reports).toEqual([
    { reason: 'other', comment: 'Уточнення', quizId: details.id },
  ])
})

test('прихований рейтинг і заборонене копіювання не відкривають відповідні дії', async () => {
  server.use(
    http.get('*/api/quizzes/react', () =>
      HttpResponse.json({
        ...details,
        allowCopy: false,
        sourceTitle: 'Перша версія',
        sourceAuthor: 'Юля',
      }),
    ),
    http.get('*/api/quizzes/react/rules', () =>
      HttpResponse.json({
        versionId: 'version',
        remaining: 0,
        active: null,
        votingClosed: false,
        durationSeconds: null,
        questionCount: 2,
        rules: {
          limit: 1,
          free: true,
          game: false,
          showBoard: false,
          reveal: 'never',
        },
      }),
    ),
  )
  renderApp('/quizzes/react')
  expect(await screen.findByText('Автор приховав рейтинг.')).toBeVisible()
  expect(screen.getByText('Усі спроби використано.')).toBeVisible()
  expect(screen.queryByText('Копіювати квіз')).not.toBeInTheDocument()
  expect(screen.getByText(/Перша версія/)).toHaveTextContent('Юля')
  expect(
    screen.queryByRole('link', { name: 'Перша версія' }),
  ).not.toBeInTheDocument()
})
