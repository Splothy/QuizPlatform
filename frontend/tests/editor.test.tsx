import { fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { test, expect } from 'vitest'
import { server } from './api'
import { renderApp } from './app'
import { z } from 'zod'
import {
  quizSchema,
  startQuiz,
  newQuestion,
  type QuizDocument,
} from '../src/routes/create-quiz/quizSchema'

const payload = z.object({ revision: z.int(), document: quizSchema })
const id = '00000000-0000-4000-8000-000000000321'
const button = (name: string) => screen.getByRole('button', { name })
test('введення під час створення використовує отриману ревізію й один наступний PUT', async () => {
  const user = userEvent.setup()
  let release = () => {}
  const gate = new Promise<void>((resolve) => {
    release = resolve
  })
  const writes: unknown[] = []
  server.use(
    http.post('*/api/quizzes', async ({ request }) => {
      const document = await request.json()
      writes.push(document)
      await gate
      return HttpResponse.json({ id, revision: 3, publishedId: null, document })
    }),
    http.put('*/api/quizzes/:id/draft', async ({ request }) => {
      const data = payload.parse(await request.json())
      writes.push(data)
      return HttpResponse.json({ id, publishedId: null, ...data, revision: 4 })
    }),
  )
  const { router } = renderApp('/quizzes/new')
  const title = await screen.findByLabelText('Назва квізу')
  fireEvent.change(title, { target: { value: 'Перша версія' } })
  await user.click(button('Зберегти'))
  await waitFor(() => expect(writes).toHaveLength(1))
  fireEvent.change(title, { target: { value: 'Під час запиту' } })
  fireEvent.change(title, { target: { value: 'Остання версія' } })
  release()
  await screen.findByText('Збережено')
  await waitFor(() =>
    expect(router.state.location.pathname).toBe('/drafts/' + id + '/edit'),
  )
  expect(writes).toHaveLength(2)
  expect(writes[1]).toMatchObject({
    revision: 3,
    document: { title: 'Остання версія' },
  })
  expect(screen.getByLabelText('Назва квізу')).toHaveValue('Остання версія')
})

test('переміщення не змінює ID запитань і варіантів, порожня пара починається з двох елементів', async () => {
  const user = userEvent.setup()
  const base = startQuiz()
  const second = newQuestion('text')
  const [first] = base.questions
  const original = first.options ?? []
  const draft = {
    id,
    revision: 7,
    publishedId: null,
    document: { ...base, questions: [first, second] },
  }
  let saved: QuizDocument | undefined
  server.use(
    http.get('*/api/quizzes/:id/draft', () => HttpResponse.json(draft)),
    http.put('*/api/quizzes/:id/draft', async ({ request }) => {
      const data = payload.parse(await request.json())
      saved = data.document
      return HttpResponse.json({ ...draft, document: saved, revision: 8 })
    }),
  )
  renderApp('/drafts/' + id + '/edit')
  await screen.findByLabelText('Текст питання')
  await user.click(button('Перемістити відповідь А вниз'))
  await user.click(button('Перемістити запитання вниз'))
  await user.click(button('Додати запитання'))
  await user.selectOptions(
    screen.getByRole('combobox', { name: 'Тип запитання' }),
    'matching',
  )
  expect(screen.getAllByLabelText(/^Пара /)).toHaveLength(2)
  await user.click(button('Зберегти'))
  await screen.findByText('Збережено')
  expect(saved?.questions.map((q) => q.id).slice(0, 2)).toEqual([
    second.id,
    first.id,
  ])
  expect(saved?.questions[1].options?.[0].id).toEqual(original[1].id)
  expect(saved?.questions[1].options?.[1].id).toEqual(original[0].id)
  expect(saved?.questions[2].type).toBe('matching')
})
