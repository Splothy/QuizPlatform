import { screen, within, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { expect, test } from 'vitest'
import { server } from './api'
import { renderApp } from './app'

const id = crypto.randomUUID()
const qid = crypto.randomUUID()
const first = crypto.randomUUID()
const second = crypto.randomUUID()
const base = '*/api/attempts/' + id
const now = new Date()
const clock = {
  serverNow: now.toISOString(),
  deadlineUtc: null,
  disconnectAt: new Date(now.getTime() + 900000).toISOString(),
}
const question = {
  id: qid,
  type: 'single',
  text: 'Столиця України?',
  points: 10,
  revision: 0,
  confirmed: false,
  answered: false,
  anonymous: false,
  singleChoice: false,
  matches: [],
  options: [
    { id: first, text: 'Київ' },
    { id: second, text: 'Львів' },
  ],
}
const view = {
  attemptId: id,
  position: 1,
  total: 1,
  epoch: 1,
  free: false,
  question,
  ...clock,
}
const result = http.get(base + '/result', () =>
  HttpResponse.json({ points: 10, maximum: 10, thanks: false }),
)
const done = { attemptId: id, finishedAt: now.toISOString() }

test('явний старт повторює запит без нової спроби та надсилає підтвердження з даними вкладки', async () => {
  const user = userEvent.setup()
  const starts: unknown[] = []
  const headers: string[][] = []
  const answers: unknown[] = []
  server.use(
    http.post('*/api/quizzes/react/attempts', async ({ request }) => {
      starts.push(await request.json())
      return starts.length === 1
        ? HttpResponse.error()
        : HttpResponse.json(view)
    }),
    http.get(base + '/current', () => HttpResponse.json(view)),
    http.post(base + '/answers', async ({ request }) => {
      headers.push(
        ['X-Quiz-Tab', 'X-Quiz-Epoch'].map(
          (key) => request.headers.get(key) ?? '',
        ),
      )
      answers.push(await request.json())
      return HttpResponse.json({
        ...done,
        feedback: { questionId: qid, key: { correct: [first] } },
      })
    }),
    result,
  )
  renderApp('/quizzes/react')
  const start = await screen.findByText('Почати тест')
  expect(starts).toHaveLength(0)
  await user.click(start)
  await user.click(await screen.findByText('Повторити запит'))
  await user.click(await screen.findByText('Київ'))
  await screen.findByText('10 з 10 балів')
  expect(starts[1]).toEqual(starts[0])
  expect(starts[0]).toMatchObject({
    tabId: headers[0][0],
    requestId: expect.any(String),
  })
  expect(headers[0][1]).toBe('1')
  expect(answers).toEqual([
    {
      questionId: qid,
      revision: 0,
      confirm: true,
      answer: { selected: [first] },
      requestId: expect.any(String),
    },
  ])
  expect(screen.getByText('Правильна відповідь')).toBeVisible()
})
test('продовження активної спроби без POST старту, передача вкладки лише за підтвердженням', async () => {
  const user = userEvent.setup()
  const calls: string[] = []
  let epoch = ''
  server.use(
    http.get('*/api/quizzes/react/rules', () =>
      HttpResponse.json({
        versionId: 'version',
        remaining: 0,
        questionCount: 1,
        durationSeconds: null,
        active: { id, sameDevice: true, epoch: 3 },
        votingClosed: false,
        rules: {
          limit: 1,
          free: false,
          game: false,
          showBoard: false,
          reveal: 'never',
        },
      }),
    ),
    http.get(base + '/current', () =>
      HttpResponse.json(
        { title: 'Another tab controls this attempt.', epoch: 4 },
        { status: 409 },
      ),
    ),
    http.post(base + '/take-over', ({ request }) => {
      calls.push(request.headers.get('X-Quiz-Epoch') ?? '')
      return HttpResponse.json({ ...view, epoch: 5 })
    }),
    http.post(base + '/answers', ({ request }) => {
      epoch = request.headers.get('X-Quiz-Epoch') ?? ''
      return HttpResponse.json(done)
    }),
    result,
  )
  renderApp('/quizzes/react')
  await user.click(await screen.findByText('Продовжити тест'))
  const transfer = await screen.findByText('Продовжити тут')
  expect(calls).toEqual([])
  await user.click(transfer)
  await user.click(await screen.findByText('Київ'))
  await screen.findByText('Тест завершено')
  expect(calls).toEqual(['4'])
  expect(epoch).toBe('5')
  expect(screen.queryByText('Правильна відповідь')).toBeNull()
})
test('вільна навігація, підтверджений анонімний голос та пропуски', async () => {
  const user = userEvent.setup()
  const next = crypto.randomUUID()
  const current = {
    ...view,
    free: true,
    total: 2,
    progress: [
      { questionId: qid, answered: false },
      { questionId: next, answered: false },
    ],
    question: {
      ...question,
      type: 'poll',
      singleChoice: true,
      anonymous: true,
    },
  }
  const requests: unknown[] = []
  server.use(
    http.get(base + '/current', () => HttpResponse.json(current)),
    http.post(base + '/answers', async ({ request }) => {
      requests.push(await request.json())
      return HttpResponse.json({
        ...current,
        question: {
          ...current.question,
          revision: 1,
          confirmed: true,
          answered: true,
        },
      })
    }),
    http.post(base + '/finish', async ({ request }) => {
      requests.push(await request.json())
      return requests.length === 2
        ? HttpResponse.json({
            ...clock,
            confirmationRequired: true,
            skipped: [{ id: next, number: 2 }],
          })
        : HttpResponse.json(done)
    }),
    result,
  )
  renderApp('/attempts/' + id)
  await user.click(await screen.findByText('Львів'))
  expect(requests).toHaveLength(0)
  await user.click(screen.getByText('Підтвердити голос'))
  await screen.findByText(/Голос зараховано/)
  expect(screen.getByRole('button', { name: 'Львів' })).toBeDisabled()
  await user.click(screen.getByText('Завершити тест'))
  const modal = within(await screen.findByRole('dialog'))
  expect(modal.getByText('2')).toBeVisible()
  await user.click(modal.getByText('Завершити тест'))
  await screen.findByText('Тест завершено')
  expect(requests).toEqual([
    expect.objectContaining({ answer: { selected: [second] }, confirm: true }),
    { confirm: false },
    { confirm: true },
  ])
})
test('після дедлайну клієнт читає нове запитання із сервера', async () => {
  let expired = false
  const due = new Date(now.getTime() + 100).toISOString()
  server.use(
    http.get(base + '/current', () =>
      HttpResponse.json(
        expired
          ? {
              ...view,
              question: {
                ...question,
                id: crypto.randomUUID(),
                text: 'Наступне запитання',
              },
            }
          : { ...view, questionDeadlineUtc: due },
      ),
    ),
  )
  renderApp('/attempts/' + id)
  await screen.findByText(question.text)
  expired = true
  await waitFor(() =>
    expect(screen.getByText('Наступне запитання')).toBeVisible(),
  )
})
