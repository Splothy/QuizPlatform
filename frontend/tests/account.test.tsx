import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { renderApp } from './app'
import { server, account } from './api'

const ok = () => new HttpResponse(null, { status: 204 })
const guid = '00000000-0000-4000-8000-000000000123'
test('кабінет вимагає повного сеансу й зберігає маршрут для повернення', async () => {
  const list = vi.fn()
  server.use(
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
    http.get('*/api/attempts/mine', list),
  )
  const { router } = renderApp('/account/history')
  await screen.findByRole('heading', { name: 'Вхід' })
  expect(
    new URLSearchParams(router.state.location.search).get('redirectTo'),
  ).toBe('/account/history')
  expect(list).not.toHaveBeenCalled()
})
test('зміна імені не перезаписує нікнейм, разом з аватаром передаємо лише доступні поля', async () => {
  const body: unknown[] = []
  server.use(
    http.put('*/api/auth/me', async ({ request }) => {
      body.push(await request.json())
      return ok()
    }),
  )
  const user = userEvent.setup()
  renderApp('/account')
  fireEvent.change(await screen.findByLabelText('Ім’я'), {
    target: { value: 'Ольга' },
  })
  await user.click(screen.getByRole('radio', { name: 'Коралова зірка' }))
  await user.click(screen.getByRole('button', { name: 'Зберегти зміни' }))
  await screen.findByText('Зміни збережено')
  expect(body).toEqual([
    {
      firstName: 'Ольга',
      lastName: account.lastName,
      nickname: account.nickname,
      profileType: account.profileType,
      avatar: 1,
    },
  ])
})
test('скасування виходу не надсилає запит logout і залишає правки у формі', async () => {
  const logout = vi.fn(ok)
  server.use(http.post('*/api/auth/logout', logout))
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  try {
    const user = userEvent.setup()
    renderApp('/account')
    const nickname = await screen.findByLabelText('Нікнейм')
    fireEvent.change(nickname, { target: { value: 'Квібу' } })
    await user.click(screen.getByRole('button', { name: 'Вийти' }))
    expect(confirm).toHaveBeenCalledOnce()
    expect(logout).not.toHaveBeenCalled()
    expect(nickname).toHaveValue('Квібу')
  } finally {
    confirm.mockRestore()
  }
})
test('сповіщення прочитане лише після натискання, лічильник синхронізується', async () => {
  const read = vi.fn(ok)
  server.use(
    http.get('*/api/notifications/unread-count', () =>
      HttpResponse.json({ count: read.mock.calls.length ? 0 : 1 }),
    ),
    http.get('*/api/notifications', () =>
      HttpResponse.json({
        total: 1,
        items: [
          {
            id: guid,
            message: 'Категорію схвалено',
            createdAt: '2026-12-30T12:00:00Z',
            readAt: read.mock.calls.length ? '2026-12-30T12:01:00Z' : null,
          },
        ],
      }),
    ),
    http.post('*/api/notifications/' + guid + '/read', read),
  )
  const user = userEvent.setup()
  renderApp('/account')
  await user.click(await screen.findByRole('link', { name: /непрочитаних 1/ }))
  const notification = await screen.findByRole('button', {
    name: /Категорію схвалено/,
  })
  expect(read).not.toHaveBeenCalled()
  await user.click(notification)
  await waitFor(() => expect(notification).not.toBeInTheDocument())
  expect(read).toHaveBeenCalledOnce()
  expect(
    screen.queryByRole('link', { name: /непрочитаних/ }),
  ).not.toBeInTheDocument()
})
test('активна гра забороняє видалення до введення пароля', async () => {
  server.use(
    http.get('*/api/auth/me/deletion', () =>
      HttpResponse.json({
        owner: false,
        activeGameOrAttempt: true,
        canDelete: false,
        quizzesToTrash: 1,
        alreadyInTrash: 2,
        quizRecoveryHours: 24,
        accountRecoveryDays: 30,
      }),
    ),
  )
  const user = userEvent.setup()
  renderApp('/account/security')
  await user.click(
    await screen.findByRole('button', { name: 'Видалити акаунт' }),
  )
  const dialog = within(await screen.findByRole('dialog'))
  await dialog.findByText(/Спочатку заверши/)
  expect(dialog.queryByLabelText('Поточний пароль')).not.toBeInTheDocument()
  expect(
    dialog.queryByRole('button', { name: 'Видалити акаунт' }),
  ).not.toBeInTheDocument()
})
test('обидва коди зміни пошти зберігають нулі, підтвердження не повторює пароль', async () => {
  const bodies: unknown[] = []
  server.use(
    http.post('*/api/auth/me/email', async ({ request }) => {
      bodies.push(await request.json())
      return HttpResponse.json({ requestId: guid }, { status: 202 })
    }),
    http.post('*/api/auth/me/email/confirm', async ({ request }) => {
      bodies.push(await request.json())
      return new HttpResponse(null, { status: 400 })
    }),
  )
  const user = userEvent.setup()
  renderApp('/account/security')
  await user.click(await screen.findByRole('button', { name: 'Змінити пошту' }))
  const dialog = within(await screen.findByRole('dialog'))
  const fill = (el: HTMLElement, value: string) =>
    fireEvent.change(el, { target: { value } })
  fill(dialog.getByLabelText('Нова пошта'), 'new@example.test')
  fill(dialog.getByLabelText('Поточний пароль'), 'test-only-password')
  await user.click(dialog.getByText('Надіслати коди'))
  fill(await dialog.findByLabelText(/Код зі старої/), '001234')
  fill(dialog.getByLabelText(/Код із нової/), '000456')
  await user.click(dialog.getByText('Підтвердити зміну пошти'))
  await dialog.findByText(/Перевір обидва коди/)
  expect(bodies).toEqual([
    { newEmail: 'new@example.test', proof: { password: 'test-only-password' } },
    { requestId: guid, oldCode: '001234', newCode: '000456' },
  ])
})
test('прив’язка Google після повернення потребує підтвердження користувача', async () => {
  const link = vi.fn(ok)
  server.use(
    http.get('*/api/auth/google/result', () =>
      HttpResponse.json({ mode: 'link' }),
    ),
    http.post('*/api/auth/google/complete', link),
  )
  const user = userEvent.setup()
  renderApp('/auth/google')
  const button = await screen.findByRole('button', {
    name: 'Прив’язати Google',
  })
  expect(link).not.toHaveBeenCalled()
  await user.click(button)
  await screen.findByRole('heading', { name: 'Безпека акаунта' })
  expect(link).toHaveBeenCalledOnce()
})
test('Google без пароля не можна від’єднати й видалення не запускається від самого повернення з Google', async () => {
  const remove = vi.fn(ok)
  server.use(
    http.get('*/api/auth/session', () =>
      HttpResponse.json({ ...account, googleLinked: true, hasPassword: false }),
    ),
    http.get('*/api/auth/google/result', () =>
      HttpResponse.json({ mode: 'delete' }),
    ),
    http.get('*/api/auth/me/deletion', () =>
      HttpResponse.json({
        owner: false,
        activeGameOrAttempt: false,
        canDelete: true,
        quizzesToTrash: 2,
        alreadyInTrash: 1,
        quizRecoveryHours: 24,
        accountRecoveryDays: 30,
      }),
    ),
    http.post('*/api/auth/me/delete', remove),
  )
  const user = userEvent.setup()
  renderApp('/auth/google')
  await screen.findByText(/остаточно видалено через 24 год/)
  expect(screen.getByRole('checkbox')).not.toBeChecked()
  expect(remove).not.toHaveBeenCalled()
  await user.click(screen.getByRole('link', { name: 'До безпеки акаунта' }))
  await screen.findByRole('button', { name: 'Створити пароль через Google' })
  expect(screen.queryByText('Від’єднати Google')).not.toBeInTheDocument()
})
