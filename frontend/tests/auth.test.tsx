import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { renderApp } from './app'
import { server, account } from './api'
import { sessionQuery } from '../src/shared/api/accountApi'

const password = 'a-new-test-password'
const denied = () => new HttpResponse(null, { status: 401 })
const ok = () => new HttpResponse(null, { status: 204 })
function guest() {
  server.use(http.get('*/api/auth/session', denied))
}
function fill(label: string, value: string) {
  fireEvent.change(screen.getByLabelText(label, { selector: 'input,select' }), {
    target: { value },
  })
}

test('реєстрація пропонує нік, зберігає початкові нулі і продовжує після конфлікту', async () => {
  guest()
  const user = userEvent.setup()
  const requests: unknown[] = []
  server.use(
    http.post('*/api/auth/nickname-suggestion', () =>
      HttpResponse.json({ nickname: 'Olena' }),
    ),
    http.post('*/api/auth/register', async ({ request }) => {
      requests.push(await request.json())
      return HttpResponse.json({ requestId: 'id' }, { status: 202 })
    }),
    http.post('*/api/auth/verify-email', async ({ request }) => {
      requests.push(await request.json())
      return requests.length === 2
        ? HttpResponse.json(
            { requestId: 'id', error: 'nickname_taken', continuation: 'proof' },
            { status: 409 },
          )
        : ok()
    }),
  )
  renderApp('/register')
  await screen.findByLabelText('Ім’я')
  fill('Ім’я', 'Олена')
  fill('Прізвище', 'Коваль')
  expect(await screen.findByDisplayValue('Olena')).toBeVisible()
  fill('Нікнейм', 'Olena #1')
  fill('Тип профілю', 'Teacher')
  fill('Електронна пошта', account.email)
  fill('Пароль', password)
  fill('Повтори пароль', password)
  await user.click(screen.getByText('Створити акаунт'))
  await screen.findByLabelText('Код із листа')
  expect(screen.getByText(/Надіслати код ще раз/)).toBeDisabled()
  fill('Код із листа', '001234')
  await user.click(screen.getByText('Підтвердити пошту'))
  await screen.findByLabelText('Новий нікнейм')
  fill('Новий нікнейм', 'новий нік')
  await user.click(screen.getByText('Завершити реєстрацію'))
  await screen.findByText('Пошту підтверджено')
  expect(requests).toEqual([
    {
      firstName: 'Олена',
      lastName: 'Коваль',
      nickname: 'Olena #1',
      profileType: 'Teacher',
      password,
      email: account.email,
    },
    { requestId: 'id', code: '001234' },
    { requestId: 'id', nickname: 'новий нік', continuation: 'proof' },
  ])
  expect(localStorage.length).toBe(0)
})

test('повторна відправка заміняє заявку тільки після 60 секунд', async () => {
  guest()
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval', 'Date'] })
  const user = userEvent.setup()
  let calls = 0
  let reset: unknown
  server.use(
    http.post('*/api/auth/forgot-password', () =>
      HttpResponse.json({ requestId: String(++calls) }, { status: 202 }),
    ),
    http.post('*/api/auth/reset-password', async ({ request }) => {
      reset = await request.json()
      return ok()
    }),
  )
  renderApp('/forgot-password')
  await screen.findByLabelText('Електронна пошта')
  fill('Електронна пошта', account.email)
  await user.click(screen.getByText('Надіслати код'))
  const resend = await screen.findByText(/Надіслати код ще раз/)
  act(() => vi.advanceTimersByTime(59000))
  expect(resend).toBeDisabled()
  act(() => vi.advanceTimersByTime(1000))
  await user.click(resend)
  await screen.findByText(/через 60 с/)
  fill('Код із листа', '012345')
  fill('Новий пароль', password)
  fill('Повтори пароль', password)
  await user.click(screen.getByText('Змінити пароль'))
  await screen.findByText('Пароль змінено')
  expect(reset).toEqual({ requestId: '2', password, code: '012345' })
})

test('відновлення видаленого акаунта передає підтвердження і резервний код', async () => {
  guest()
  let proof: unknown
  server.use(
    http.post('*/api/auth/restore', async ({ request }) => {
      proof = await request.json()
      return ok()
    }),
  )
  const user = userEvent.setup()
  renderApp('/restore')
  await screen.findByLabelText('Електронна пошта')
  fill('Електронна пошта', account.email)
  fill('Пароль', password)
  await user.click(screen.getByRole('checkbox'))
  fill('Одноразовий резервний код (якщо ввімкнено 2FA)', 'backup-code')
  await user.click(screen.getByText('Відновити акаунт'))
  await screen.findByText('Акаунт відновлено')
  expect(proof).toEqual({
    email: account.email,
    proof: { password, code: 'backup-code', recovery: true },
  })
})

test('Google бере режим із cookie через API, строк дії та редирект контролює застосунок', async () => {
  guest()
  const user = userEvent.setup()
  const complete = vi.fn(() => HttpResponse.json({ next: '2fa' }))
  server.use(
    http.get('*/api/auth/google/result', () =>
      HttpResponse.json({ mode: 'login', firstName: null, lastName: null }),
    ),
    http.post('*/api/auth/google/complete', complete),
  )
  renderApp('/auth/google?mode=register&redirectTo=https://example.com')
  await user.click(await screen.findByText('Продовжити'))
  expect(await screen.findByText('Підтверди вхід')).toBeVisible()
  expect(complete).toHaveBeenCalledTimes(1)
})
test('після закінчення Google-сеансу не відправляє complete', async () => {
  guest()
  const complete = vi.fn(denied)
  server.use(
    http.get('*/api/auth/google/result', denied),
    http.post('*/api/auth/google/complete', complete),
  )
  renderApp('/auth/google')
  await screen.findByRole('alert')
  expect(complete).not.toHaveBeenCalled()
})

test('обов’язкове налаштування 2FA показує коди один раз до переходу', async () => {
  const user = userEvent.setup()
  let active = false
  server.use(
    http.get('*/api/auth/session', () =>
      active
        ? HttpResponse.json({
            ...account,
            role: 'Admin',
            twoFactorEnabled: true,
          })
        : denied(),
    ),
    http.post('*/api/auth/login', () => HttpResponse.json({ next: 'setup' })),
    http.post('*/api/auth/2fa/setup', () =>
      HttpResponse.json({
        key: 'TESTKEY',
        uri: 'otpauth://totp/test?secret=TESTKEY',
      }),
    ),
    http.post('*/api/auth/2fa/enable', () => {
      active = true
      return HttpResponse.json({ recoveryCodes: ['CODE-ONE', 'CODE-TWO'] })
    }),
  )
  const { client } = renderApp('/login')
  await screen.findByLabelText('Електронна пошта')
  fill('Електронна пошта', account.email)
  fill('Пароль', password)
  await user.click(screen.getByText('Увійти'))
  await user.click(await screen.findByText('Отримати QR-код'))
  await screen.findByText('TESTKEY')
  fill('Код Authenticator', '123456')
  await user.click(screen.getByText('Увімкнути 2FA'))
  await screen.findByText('CODE-ONE')
  expect(screen.queryByText('TESTKEY')).not.toBeInTheDocument()
  expect(
    JSON.stringify(
      client
        .getQueryCache()
        .getAll()
        .map((q) => q.state.data),
    ),
  ).not.toContain('CODE-ONE')
  await user.click(screen.getByRole('checkbox'))
  await user.click(screen.getByText('Продовжити'))
  await screen.findByText('Хто швидше відповість?')
  expect(screen.queryByText('CODE-ONE')).not.toBeInTheDocument()
})

test('учитель без прав адміністратора не запитує огляд, при втраті сеансу профіль закривається', async () => {
  const overview = vi.fn(denied)
  server.use(
    http.get('*/api/auth/session', () =>
      HttpResponse.json({ ...account, profileType: 'Teacher' }),
    ),
    http.get('*/api/admin/overview', overview),
  )
  const { client, router } = renderApp('/admin')
  await screen.findByText('Учитель')
  expect(screen.getByText('Користувач')).toBeVisible()
  expect(overview).not.toHaveBeenCalled()
  server.use(http.get('*/api/auth/session', denied))
  await act(async () => {
    await client.invalidateQueries({ queryKey: sessionQuery.queryKey })
  })
  await waitFor(() => expect(router.state.location.pathname).toBe('/login'))
  expect(screen.queryByText(account.email)).not.toBeInTheDocument()
})

test.each(['Admin', 'SuperAdmin'])(
  'роль %s відкриває захищений огляд',
  async (role) => {
    server.use(
      http.get('*/api/auth/session', () =>
        HttpResponse.json({ ...account, role, twoFactorEnabled: true }),
      ),
      http.get('*/api/admin/overview', () =>
        HttpResponse.json({
          users: 31,
          liveGames: 2,
          blockedUsers: 0,
          quizzes: 12,
          pendingCategories: 1,
          pendingReviews: 0,
        }),
      ),
    )
    renderApp('/admin')
    expect(await screen.findByText('31')).toBeVisible()
  },
)
