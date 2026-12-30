import { screen } from '@testing-library/react'
import { test, expect } from 'vitest'
import { http, HttpResponse } from 'msw'
import userEvent from '@testing-library/user-event'
import { renderApp } from './app'
import { server } from './api'
const id = crypto.randomUUID(),
  qid = crypto.randomUUID(),
  option = crypto.randomUUID(),
  participantId = crypto.randomUUID()
const route = '/attempts/' + id + '/result'
const score = {
  points: 80,
  maximum: 100,
  thanks: false,
  available: true,
  durationMs: 12000,
  completed: 2,
  bestPoints: 95,
  participantId,
}
function result(data: object) {
  server.use(http.get('*/api' + route, () => HttpResponse.json(data)))
  renderApp(route)
}
test('підсумок показує лише відкриті поля, історію запитує при розгортанні', async () => {
  const user = userEvent.setup()
  let history = 0
  server.use(
    http.get('*/api/participants/' + participantId + '/attempts', () => {
      history++
      return HttpResponse.json({ total: 0, items: [] })
    }),
  )
  result({ ...score, details: null, showBoard: false })
  expect(
    await screen.findByRole('img', { name: 'Результат 80%' }),
  ).toBeVisible()
  expect(screen.getByText('95 / 100')).toBeVisible()
  expect(
    screen.queryByText(/Неправильних|Місце в рейтингу|Рейтинг запуску/),
  ).not.toBeInTheDocument()
  expect(history).toBe(0)
  await user.click(screen.getByText(/Історія спроб/))
  await screen.findByText(/Немає завершених спроб/)
  expect(history).toBeGreaterThan(0)
})
test('після очищення є лише підсумок', async () => {
  result({ ...score, available: false })
  await screen.findByText(/Строк деталізації завершився/)
  expect(screen.queryByText(/Історія спроб/)).not.toBeInTheDocument()
})
test('опитування не має оцінки, прихований розподіл не розкривається навіть з полями в DTO', async () => {
  const user = userEvent.setup()
  result({
    thanks: true,
    points: null,
    maximum: null,
    statistics: {
      questions: [],
      choices: [],
      labels: [
        {
          id: qid,
          number: 1,
          text: 'Вибір',
          type: 'poll',
          options: [{ id: option, text: 'Варіант А' }],
        },
      ],
      polls: [
        {
          questionId: qid,
          total: 4,
          ended: true,
          anonymous: true,
          distribution: [{ id: option, votes: 4, percent: 100 }],
        },
      ],
    },
  })
  await screen.findByText(/Дякуємо за участь/)
  expect(
    screen.queryByRole('img', { name: /Результат/ }),
  ).not.toBeInTheDocument()
  await user.click(screen.getByText('Статистика запитань'))
  expect(screen.getByText(/менше 5/)).toBeVisible()
  expect(screen.queryByText('Варіант А')).toBeNull()
})
test('доступні правильні варіанти, деталі й рейтинг запуску', async () => {
  const user = userEvent.setup()
  server.use(
    http.get('*/api/runs/' + id + '/leaderboard', () =>
      HttpResponse.json({
        total: 1,
        items: [
          {
            name: 'Марія',
            place: 1,
            points: 99,
            maximum: 100,
            percent: 99,
            averageMs: null,
            durationMs: 9500,
          },
        ],
      }),
    ),
  )
  result({
    ...score,
    runId: id,
    showBoard: true,
    details: [
      {
        id: qid,
        type: 'single',
        text: 'Місто',
        elapsedMs: 1234,
        options: [{ id: option, text: 'Київ' }],
        key: { correct: [option] },
        score: { correct: false, points: 0, maximum: 20 },
      },
    ],
  })
  await user.click(await screen.findByText('Відповіді за запитаннями'))
  expect(screen.getByText('Київ')).toBeVisible()
  await user.click(screen.getByText('Рейтинг запуску'))
  const row = await screen.findByText('Марія')
  expect(row.closest('li')).toHaveTextContent('99 / 100')
})
