import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { server } from './api'
import { renderApp } from './app'

async function fillQuiz(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Назва квізу'), 'Новий квіз')
  await user.click(screen.getByRole('button', { name: 'Про квіз' }))
  await user.type(screen.getByLabelText('Опис'), 'Опис квізу')
  await user.click(screen.getByLabelText('Веброзробка'))
  await user.click(screen.getByRole('button', { name: 'До запитань' }))
  await user.type(screen.getByLabelText('Текст питання'), 'Скільки буде 1 + 1?')
  for (const [index, letter] of ['А', 'Б', 'В', 'Г'].entries()) {
    await user.type(
      screen.getByLabelText('Відповідь ' + letter),
      String(index + 1),
    )
  }
  await user.click(screen.getByLabelText('Правильна відповідь Б'))
}

test('невалідна форма пояснює помилки біля полів і не надсилає POST', async () => {
  const user = userEvent.setup()
  const post = vi.fn(() => new HttpResponse(null, { status: 400 }))
  server.use(http.post('*/api/quizzes', post))
  renderApp('/quizzes/new')
  await user.click(await screen.findByRole('button', { name: 'Опублікувати' }))
  const title = screen.getByLabelText('Назва квізу')
  expect(document.title).toBe('Створення квізу · Quiboo')
  expect(title).toHaveAttribute('aria-invalid', 'true')
  expect(title).toHaveAccessibleDescription('Вкажи назву квізу.')
  expect(screen.getByLabelText('Опис')).toHaveAttribute('aria-invalid', 'true')
  expect(screen.getByText('Вибери хоча б одну категорію.')).toBeVisible()
  expect(post).not.toHaveBeenCalled()
})

test('конфлікт 409 не очищає форму', async () => {
  const user = userEvent.setup()
  server.use(
    http.post('*/api/quizzes', () => new HttpResponse(null, { status: 409 })),
  )
  renderApp('/quizzes/new')
  await fillQuiz(user)
  await user.click(screen.getByRole('button', { name: 'Зберегти' }))
  expect(await screen.findByText(/Конфлікт даних/)).toBeVisible()
  expect(screen.getByLabelText('Назва квізу')).toHaveValue('Новий квіз')
  expect(screen.getByLabelText('Текст питання')).toHaveValue(
    'Скільки буде 1 + 1?',
  )
  expect(screen.getByLabelText('Правильна відповідь Б')).toBeChecked()
})

test('один захищений POST зберігає приватну чернетку без публікації', async () => {
  const user = userEvent.setup()
  const bodies: unknown[] = []
  let csrf: string | null = null
  server.use(
    http.post('*/api/quizzes', async ({ request }) => {
      csrf = request.headers.get('X-CSRF-Token')
      const document = await request.json()
      bodies.push(document)
      await delay(130)
      return HttpResponse.json(
        {
          id: '10000000-0000-4000-8000-000000000000',
          publishedId: null,
          revision: 1,
          document,
        },
        { status: 201 },
      )
    }),
  )
  renderApp()
  await screen.findByText('Основи React')
  await user.click(screen.getByRole('link', { name: 'Створити гру' }))
  await fillQuiz(user)
  await user.dblClick(screen.getByRole('button', { name: 'Зберегти' }))
  await screen.findByText('Збереження…')
  expect(screen.getByRole('button', { name: 'Зберегти' })).toBeDisabled()
  expect(await screen.findByText('Збережено')).toBeVisible()
  expect(csrf).toBe('test-token')
  expect(bodies).toHaveLength(1)
  expect(bodies[0]).toMatchObject({
    title: 'Новий квіз',
    categoryIds: ['web'],
    defaults: { seconds: 0 },
    questions: [
      {
        id: expect.any(String),
        type: 'single',
        options: [
          { text: '1', correct: false },
          { text: '2', correct: true },
          { text: '3', correct: false },
          { text: '4', correct: false },
        ],
      },
    ],
  })
  expect(screen.getByRole('button', { name: 'Перегляд' })).toBeEnabled()
  expect(screen.getByLabelText('Назва квізу')).toHaveValue('Новий квіз')
})
