import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { account, server } from './api'
import { renderApp } from './app'

const id = '01871234-1234-4123-abcd-000000000001'
const other = '01871234-1234-4123-abcd-000000000002'
const row = {
  ...account,
  id,
  blockedUntil: null,
  blockQuizzes: false,
  deletedAt: null,
  quizzes: 1,
  overrides: {
    quizLimit: null,
    questionLimit: null,
    playerLimit: null,
    storageMb: null,
  },
}
function list(items: unknown[]) {
  return HttpResponse.json({
    items,
    total: items.length,
    pageNumber: 1,
    pageSize: 15,
  })
}
function admin(role = 'Admin') {
  server.use(
    http.get('*/api/auth/session', () =>
      HttpResponse.json({
        ...account,
        id: other,
        nickname: 'Власник',
        role,
        twoFactorEnabled: true,
      }),
    ),
    http.get('*/api/admin/overview', () =>
      HttpResponse.json({
        users: 54,
        liveGames: 0,
        quizzes: 20,
        blockedUsers: 1,
        pendingCategories: 2,
        pendingReviews: 3,
      }),
    ),
  )
}
test.each(['settings', 'monitoring'])(
  'прямий перехід Admin на %s повертає до огляду без запиту',
  async (section) => {
    admin()
    const denied = vi.fn(() => new HttpResponse(null, { status: 403 }))
    server.use(http.get('*/api/admin/' + section, denied))
    const { router } = renderApp('/admin/' + section)
    expect(await screen.findByText('54')).toBeVisible()
    expect(router.state.location.pathname).toBe('/admin')
    expect(screen.queryByRole('link', { name: 'Моніторинг' })).toBeNull()
    expect(denied).not.toHaveBeenCalled()
  },
)

test('Admin керує тільки User і передає строк, причину та вибір квізів із CSRF', async () => {
  admin()
  const user = userEvent.setup()
  const save = vi.fn()
  server.use(
    http.get('*/api/admin/users', () =>
      list([row, { ...row, id: other, role: 'Admin' }]),
    ),
    http.post('*/api/admin/users/' + id + '/block', async ({ request }) => {
      save(request.headers.get('X-CSRF-Token'), await request.json())
      return new HttpResponse(null, { status: 204 })
    }),
  )
  renderApp('/admin/users')
  await user.click(await screen.findByText('Керувати'))
  expect(screen.queryByText('Змінити роль')).toBeNull()
  await user.click(screen.getByText('Заблокувати'))
  const dialog = within(screen.getByRole('dialog'))
  await user.type(dialog.getByLabelText('Причина'), 'Спам')
  await user.selectOptions(dialog.getByLabelText('Термін блокування'), '7')
  await user.click(dialog.getByLabelText('Також заблокувати квізи'))
  await user.click(dialog.getByRole('button', { name: 'Заблокувати' }))
  await waitFor(() =>
    expect(save).toHaveBeenCalledWith('test-token', {
      days: 7,
      includeQuizzes: true,
      reason: 'Спам',
    }),
  )
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
})

test('SuperAdmin змінює роль тільки після підтвердження, конфлікт залишає діалог відкритим', async () => {
  admin('SuperAdmin')
  const user = userEvent.setup()
  const save = vi.fn()
  server.use(
    http.get('*/api/admin/users', () => list([row])),
    http.put('*/api/admin/users/' + id + '/role', async ({ request }) => {
      save(await request.json())
      return new HttpResponse(null, { status: 409 })
    }),
  )
  renderApp('/admin/users')
  await user.click(await screen.findByText('Керувати'))
  await user.click(screen.getByText('Змінити роль'))
  expect(save).not.toHaveBeenCalled()
  await user.click(
    within(screen.getByRole('dialog')).getByRole('button', {
      name: 'Змінити роль',
    }),
  )
  expect(await screen.findByRole('alert')).toHaveTextContent('409')
  expect(save).toHaveBeenCalledWith({ role: 'Admin' })
  expect(screen.getByRole('dialog')).toBeVisible()
})

test('зайняту категорію можна видалити тільки з перенесенням в іншу', async () => {
  admin()
  const user = userEvent.setup()
  const one = { id, name: 'Алгебра', quizzes: 2 }
  const save = vi.fn()
  server.use(
    http.get('*/api/admin/categories', () => list([one])),
    http.get('*/api/categories', () =>
      HttpResponse.json([one, { id: other, name: 'Математика' }]),
    ),
    http.delete('*/api/category-writes/' + id, ({ request }) => {
      save(new URL(request.url).searchParams.get('replacementId'))
      return new HttpResponse(null, { status: 204 })
    }),
  )
  renderApp('/admin/categories')
  await user.click(await screen.findByText('Видалити'))
  const dialog = within(screen.getByRole('dialog'))
  await dialog.findByText('Математика')
  expect(dialog.queryByRole('option', { name: 'Алгебра' })).toBeNull()
  const confirm = dialog.getByRole('button', { name: 'Видалити' })
  await user.click(confirm)
  expect(save).not.toHaveBeenCalled()
  await user.selectOptions(dialog.getByRole('combobox'), other)
  await user.click(confirm)
  await waitFor(() => expect(save).toHaveBeenCalledWith(other))
})

test('модерація скарги враховує дозволені дії', async () => {
  admin()
  const save = vi.fn()
  server.use(
    http.get('*/api/admin/reports', () =>
      list([
        {
          id,
          quizId: other,
          nickname: 'Іван',
          title: 'Географія',
          reason: 'spam',
          comment: null,
          createdAt: '2026-01-01T00:00:00Z',
          closedAt: null,
          decision: null,
          active: 1,
          canBlockUser: false,
          canModerateQuiz: true,
          canBlockQuiz: false,
        },
      ]),
    ),
    http.post(
      '*/api/admin/reports/' + id + '/decision',
      async ({ request }) => {
        save(await request.json())
        return new HttpResponse(null, { status: 204 })
      },
    ),
  )
  renderApp('/admin/reports')
  fireEvent.click(await screen.findByText('Розглянути'))
  expect(screen.queryByText('Заблокувати користувача')).toBeNull()
  expect(screen.queryByText('Заблокувати квіз')).toBeNull()
  fireEvent.change(screen.getByLabelText('Дія'), { target: { value: 'hide' } })
  fireEvent.change(screen.getByLabelText('Причина'), {
    target: { value: 'Повтор' },
  })
  fireEvent.click(screen.getByText('Підтвердити рішення'))
  await waitFor(() =>
    expect(save).toHaveBeenCalledWith({ action: 'hide', reason: 'Повтор' }),
  )
})

test('при зміні пошуку скидається сторінка, зберігається фільтр автора', async () => {
  admin()
  server.use(http.get('*/api/admin/quizzes', () => list([])))
  const { router } = renderApp('/admin/quizzes?ownerId=' + id + '&page=3')
  fireEvent.change(await screen.findByRole('searchbox'), {
    target: { value: 'Фізика' },
  })
  fireEvent.click(screen.getByText('Знайти'))
  await waitFor(() =>
    expect(
      new URLSearchParams(router.state.location.search).get('search'),
    ).toBe('Фізика'),
  )
  expect(router.state.location.search).toContain(id)
  expect(router.state.location.search).not.toContain('page=')
})
test('гостя перенаправляємо на вхід до запиту журналу', async () => {
  const read = vi.fn(() => list([]))
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
    http.get('*/api/admin/audit', read),
  )
  const { router } = renderApp('/admin/audit')
  await waitFor(() => expect(router.state.location.pathname).toBe('/login'))
  expect(
    new URLSearchParams(router.state.location.search).get('redirectTo'),
  ).toBe('/admin/audit')
  expect(read).not.toHaveBeenCalled()
})

test('анулювання гри потребує окремого підтвердження й оновлює список', async () => {
  admin()
  const stop = vi.fn(() => new HttpResponse(null, { status: 204 }))
  server.use(
    http.get('*/api/admin/live-games', () =>
      list(
        stop.mock.calls.length
          ? []
          : [
              {
                id,
                hostId: other,
                host: 'Олена',
                title: 'Географія',
                players: 7,
                capacity: 20,
                phase: 'Question',
                pausedAt: null,
                startedAt: '2026-01-03T12:00:00Z',
              },
            ],
      ),
    ),
    http.post('*/api/admin/runs/' + id + '/stop', stop),
  )
  renderApp('/admin/games')
  fireEvent.click(await screen.findByText('Анулювати'))
  fireEvent.click(screen.getByText('Скасувати'))
  expect(stop).not.toHaveBeenCalled()
  fireEvent.click(screen.getByText('Анулювати'))
  fireEvent.click(screen.getByRole('button', { name: 'Анулювати гру' }))
  expect(
    await screen.findByText('Записів на цій сторінці немає.'),
  ).toBeVisible()
  expect(stop).toHaveBeenCalledTimes(1)
})

test('для повторного підтвердження запрошення після конфлікту нікнейму не надсилаємо пароль і код знову', async () => {
  const submissions: unknown[] = []
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
    http.post('*/api/auth/verify-email', async ({ request }) => {
      submissions.push(await request.json())
      return submissions.length === 1
        ? HttpResponse.json(
            { error: 'nickname_taken', requestId: id, continuation: 'proof' },
            { status: 409 },
          )
        : new HttpResponse(null, { status: 204 })
    }),
  )
  const { router } = renderApp('/invitation')
  fireEvent.change(await screen.findByLabelText('Номер заявки'), {
    target: { value: id },
  })
  fireEvent.change(screen.getByLabelText('Код із листа'), {
    target: { value: '001234' },
  })
  fireEvent.change(screen.getByLabelText(/Пароль \(від/), {
    target: { value: 'new-test-password' },
  })
  fireEvent.click(screen.getByRole('button', { name: 'Створити акаунт' }))
  fireEvent.change(await screen.findByLabelText('Нікнейм'), {
    target: { value: 'Леся' },
  })
  fireEvent.click(screen.getByRole('button', { name: 'Створити акаунт' }))
  await waitFor(() => expect(router.state.location.pathname).toBe('/login'))
  expect(submissions).toEqual([
    { requestId: id, code: '001234', password: 'new-test-password' },
    { requestId: id, continuation: 'proof', nickname: 'Леся' },
  ])
})
