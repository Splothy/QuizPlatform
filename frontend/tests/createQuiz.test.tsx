import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { categories, quizzes, server } from './api'
import { renderApp } from './app'
import { categoriesQuery } from '../src/shared/api/quizzesApi'

async function fillQuiz(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Назва квізу'), 'Новий квіз')
  await user.type(screen.getByLabelText('Опис'), 'Опис квізу')
  await user.click(screen.getByLabelText('Веброзробка'))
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
  server.use(http.post('*/quizzes', post))
  renderApp('/quizzes/new')
  await user.click(await screen.findByRole('button', { name: 'Створити квіз' }))
  const title = screen.getByLabelText('Назва квізу')
  expect(document.title).toBe('Створення квізу · QuizPlatform')
  expect(title).toHaveAttribute('aria-invalid', 'true')
  expect(title).toHaveAccessibleDescription('Введіть щонайменше 3 символи.')
  expect(screen.getByLabelText('Текст питання')).toHaveAccessibleDescription(
    'Введіть запитання.',
  )
  expect(screen.getByText('Позначте правильну відповідь.')).toBeVisible()
  expect(post).not.toHaveBeenCalled()
})

test('конфлікт назви 409 не очищає форму', async () => {
  const user = userEvent.setup()
  server.use(
    http.post('*/quizzes', () => new HttpResponse(null, { status: 409 })),
  )
  renderApp('/quizzes/new')
  await fillQuiz(user)
  await user.click(screen.getByRole('button', { name: 'Створити квіз' }))
  expect(
    await screen.findByText('Квіз із такою назвою вже існує.'),
  ).toBeVisible()
  expect(screen.getByLabelText('Назва квізу')).toHaveValue('Новий квіз')
  expect(screen.getByLabelText('Текст питання')).toHaveValue(
    'Скільки буде 1 + 1?',
  )
  expect(screen.getByLabelText('Правильна відповідь Б')).toBeChecked()
})

test('один POST оновлює вже відкритий каталог і категорії без перезавантаження', async () => {
  const user = userEvent.setup()
  const created = {
    ...quizzes[0],
    id: 'new-id',
    title: 'Новий квіз',
    questionCount: 1,
  }
  const link = { id: created.id, title: created.title }
  const bodies: unknown[] = []
  server.use(
    http.get('*/quizzes', () =>
      HttpResponse.json(bodies.length ? [...quizzes, created] : quizzes),
    ),
    http.get('*/categories', () =>
      HttpResponse.json(
        bodies.length
          ? [
              { ...categories[0], quizzes: [...categories[0].quizzes, link] },
              categories[1],
            ]
          : categories,
      ),
    ),
    http.post('*/quizzes', async ({ request }) => {
      bodies.push(await request.json())
      await delay(100)
      return HttpResponse.json(
        { ...created, categoryIds: ['web'] },
        { status: 201 },
      )
    }),
  )
  const { client } = renderApp()
  await screen.findByText('Основи React')
  expect(screen.queryByText(created.title)).not.toBeInTheDocument()
  await user.click(screen.getByRole('link', { name: 'Створити квіз' }))
  await fillQuiz(user)
  await user.dblClick(screen.getByRole('button', { name: 'Створити квіз' }))
  expect(
    await screen.findByRole('button', { name: 'Збереження…' }),
  ).toBeDisabled()
  expect(await screen.findByText('Квіз створено!')).toBeVisible()
  expect(bodies).toHaveLength(1)
  expect(bodies[0]).toMatchObject({
    title: created.title,
    categoryIds: ['web'],
    settings: { timeLimitSeconds: null },
    questions: [
      {
        answers: [
          { text: '1', isCorrect: false },
          { text: '2', isCorrect: true },
          { text: '3', isCorrect: false },
          { text: '4', isCorrect: false },
        ],
      },
    ],
  })
  expect(
    client.getQueryData(categoriesQuery.queryKey)?.[0].quizzes,
  ).toContainEqual(link)
  await user.click(screen.getByRole('link', { name: 'До каталогу' }))
  expect(await screen.findByText(created.title)).toBeVisible()
})
