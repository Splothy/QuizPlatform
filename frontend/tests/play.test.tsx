import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { draft, server } from './api'
import { renderApp } from './app'

test('подвійне натискання зберігає одну відповідь, повтор починає чисту спробу', async () => {
  const user = userEvent.setup()
  renderApp('/drafts/react/play')
  const first = await screen.findByRole('button', { name: /useState/ })
  expect(document.title).toBe('Проходження · Основи React · Quiboo')
  expect(screen.queryByRole('timer')).not.toBeInTheDocument()
  await user.dblClick(first)
  expect(first).toBeDisabled()
  expect(screen.getByRole('button', { name: /useEffect/ })).toBeDisabled()
  expect(screen.getByText('Правильно!')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Наступне' }))
  expect(screen.getByText('Питання 2 з 2')).toBeVisible()
  await user.click(screen.getByRole('button', { name: /role/ }))
  expect(screen.getByRole('status')).toHaveTextContent(
    'Неправильно. Правильна відповідь — key',
  )
  await user.click(screen.getByRole('button', { name: 'Результат' }))
  expect(await screen.findByText('50%')).toBeVisible()
  expect(document.title).toBe('Результат · Основи React · Quiboo')
  expect(screen.getByText('Правильних відповідей — 1 з 2')).toBeVisible()
  await user.click(screen.getByRole('link', { name: 'Пройти ще раз' }))
  expect(await screen.findByText('Питання 1 з 2')).toBeVisible()
  expect(screen.getByRole('button', { name: /useState/ })).toBeEnabled()
  expect(screen.queryByText('Ваш вибір')).not.toBeInTheDocument()
})

test('тайм-аут блокує відповідь, наступне питання має окремий відлік', async () => {
  server.use(
    http.get('*/api/quizzes/react/draft', () =>
      HttpResponse.json({
        ...draft,
        document: {
          ...draft.document,
          defaults: {
            ...draft.document.defaults,
            seconds: 3,
            showAnswers: false,
          },
        },
      }),
    ),
  )
  vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
  const user = userEvent.setup()
  renderApp('/drafts/react/play')
  expect(await screen.findByRole('timer')).toHaveTextContent('3 с')
  act(() => {
    vi.advanceTimersByTime(3000)
  })
  expect(screen.getByText('Час вийшов. Питання пропущено.')).toBeVisible()
  expect(screen.getByRole('button', { name: /useState/ })).toBeDisabled()
  expect(screen.queryByText('Правильна відповідь')).not.toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Наступне' }))
  act(() => {
    vi.advanceTimersByTime(1000)
  })
  expect(screen.getByRole('timer')).toHaveTextContent('2 с')
  await user.click(screen.getByRole('button', { name: /key/ }))
  act(() => {
    vi.advanceTimersByTime(3000)
  })
  expect(screen.getByText('Відповідь прийнято.')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Результат' }))
  expect(await screen.findByText('50%')).toBeVisible()
})

test('прямий перехід до результату без спроби відкриває деталі', async () => {
  renderApp('/quizzes/react/result')
  expect(
    await screen.findByRole('heading', { name: 'Основи React' }),
  ).toBeVisible()
  expect(screen.queryByText('Результат квізу')).not.toBeInTheDocument()
})
