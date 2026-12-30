import { fireEvent, screen, within, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { expect, test, vi } from 'vitest'
import { renderApp } from './app'
import { server } from './api'
import { startQuiz, newQuestion } from '../src/routes/create-quiz/quizSchema'
import * as client from '../src/shared/api/httpClient'

const id = '00000000-0000-4000-8000-000000000123'
const version = '00000000-0000-4000-8000-000000000124'
const quiz = {
  id,
  title: 'Країни',
  revision: 4,
  publishedId: null,
  visibility: 'private',
  allowCopy: false,
  isBlocked: false,
  isHidden: false,
  reviewRequestedAt: null,
  hasUnpublishedChanges: true,
  questionCount: 1,
  deletedAt: null,
  coverId: null,
  sourceTitle: null,
  sourceAuthor: null,
  sourceId: null,
}
const usage = {
  active: 1,
  trashed: 0,
  quizLimit: 5,
  questionLimit: 50,
  usedBytes: 1024,
  limitBytes: 10240,
}
const page = { total: 1, pageNumber: 1, pageSize: 10 }
function library(
  changes: Partial<Record<keyof typeof quiz, unknown>> = {},
  limits: Partial<typeof usage> = {},
) {
  server.use(
    http.get('*/api/quizzes/mine', () =>
      HttpResponse.json({
        ...page,
        items: [{ ...quiz, ...changes }],
        usage: { ...usage, ...limits },
      }),
    ),
  )
}
const button = (name: string) => screen.findByRole('button', { name })
const dialog = async () => within(await screen.findByRole('dialog'))

test('звіт автора фільтрує за запуском, додає спроби та закриває доступ після підтвердження', async () => {
  library({ publishedId: version, hasUnpublishedChanges: false })
  const user = userEvent.setup()
  const when = '2026-10-01T00:00:00Z'
  const pid = crypto.randomUUID()
  const run = crypto.randomUUID()
  let filtered = false,
    closed = false
  let extra: unknown
  const base = '*/api/quizzes/' + id
  server.use(
    http.get(base + '/versions', () =>
      HttpResponse.json([
        {
          id: version,
          variant: 2,
          publishedAt: when,
          questionCount: 1,
          maxPoints: 10,
          durationSeconds: null,
        },
      ]),
    ),
    http.get(base + '/statistics', ({ request }) => {
      filtered = new URL(request.url).searchParams.get('runId') === run
      return HttpResponse.json({
        variants: [{ variant: 2, count: 1, completions: 1, average: 80 }],
        copyRuns: 0,
        copyCompletions: 0,
        participants: {
          ...page,
          items: [
            {
              id: pid,
              variant: 2,
              name: 'Марія',
              started: 1,
              completed: 1,
              extra: 0,
              points: 8,
              maximum: 10,
              correct: 0,
              incorrect: 1,
              durationTicks: 30000000,
              bestAt: when,
            },
          ],
        },
      })
    }),
    http.get(base + '/runs', () =>
      HttpResponse.json({
        ...page,
        items: [
          {
            id: run,
            versionId: version,
            variant: 2,
            createdAt: when,
            closesAt: closed ? '2020-01-01T00:00:00Z' : '2099-10-01T00:00:00Z',
            active: 0,
            catalog: false,
            live: false,
            rules: { limit: 1, allowFinish: false },
          },
        ],
      }),
    ),
    http.get('*/api/participants/' + pid + '/attempts', () =>
      HttpResponse.json({ total: 0, items: [] }),
    ),
    http.post(
      '*/api/runs/' + run + '/participants/' + pid + '/extra-attempts',
      async ({ request }) => {
        extra = await request.json()
        return new HttpResponse(null, { status: 204 })
      },
    ),
    http.post('*/api/runs/' + run + '/close', () => {
      closed = true
      return HttpResponse.json({})
    }),
  )
  renderApp('/account/quizzes')
  await user.click(await button('Версії й статистика'))
  const panel = await dialog()
  expect(await panel.findByText('80%')).toBeVisible()
  await user.click(panel.getByText('За запусками'))
  await user.click(await panel.findByText(/За запрошенням/))
  await user.click(await panel.findByText('Марія'))
  expect(filtered).toBe(true)
  await user.click(panel.getByText('Додати спроби'))
  fireEvent.change(panel.getByLabelText(/Кількість додаткових/), {
    target: { value: '3' },
  })
  await user.click(panel.getByText('Підтвердити'))
  await panel.findByText('Зміни збережено')
  expect(extra).toEqual({ count: 3 })
  await user.click(panel.getByText('Закрити доступ'))
  expect(closed).toBe(false)
  await user.click(panel.getByText('Підтвердити'))
  await waitFor(() =>
    expect(panel.queryByText('Додати спроби')).not.toBeInTheDocument(),
  )
  expect(closed).toBe(true)
})

test('ліміти з API враховують кошик, джерело копії зберігається без посилання', async () => {
  library(
    { sourceTitle: 'Земля', sourceAuthor: 'Леся' },
    { quizLimit: 2, trashed: 1, questionLimit: 17, usedBytes: 9000 },
  )
  renderApp('/account/quizzes')
  await screen.findByText('Країни')
  expect(await button('Створити квіз')).toBeDisabled()
  expect(screen.getByText(/До 17 запитань/)).toBeVisible()
  expect(screen.getByText(/Місце закінчується/)).toBeVisible()
  expect(screen.getByText(/Земля/)).toHaveTextContent('Леся')
  expect(screen.queryByRole('link', { name: 'Земля' })).not.toBeInTheDocument()
})
test('редагування опису зберігає ідентифікатори, правила та ключі, конфлікт не стирає зміни', async () => {
  library()
  const base = startQuiz()
  const document = {
    ...base,
    title: quiz.title,
    description: 'Стара версія',
    defaults: { ...base.defaults, points: 220 },
    questions: [
      {
        ...newQuestion('text'),
        id: version,
        text: 'Столиця?',
        accepted: ['Київ'],
        caseSensitive: true,
      },
    ],
  }
  const writes: unknown[] = []
  server.use(
    http.get('*/api/quizzes/:id/draft', () =>
      HttpResponse.json({ id, publishedId: null, revision: 4, document }),
    ),
    http.put('*/api/quizzes/:id/draft', async ({ request }) => {
      writes.push(await request.json())
      return HttpResponse.json(
        { title: 'Draft changed. Reload before saving.' },
        { status: 409 },
      )
    }),
  )
  const user = userEvent.setup()
  renderApp('/account/quizzes')
  await user.click(await screen.findByRole('link', { name: 'Редагувати' }))
  await user.click(await button('Про квіз'))
  const description = await screen.findByLabelText('Опис')
  fireEvent.change(description, { target: { value: 'Нова версія' } })
  await user.click(await button('Зберегти'))
  await screen.findByText(/Чернетку змінено/)
  expect(description).toHaveValue('Нова версія')
  expect(writes).toEqual([
    { revision: 4, document: { ...document, description: 'Нова версія' } },
  ])
})
test('публічна версія вимагає явного підтвердження і передає дозвіл копіювання', async () => {
  library()
  const writes: unknown[] = []
  server.use(
    http.post('*/api/quizzes/:id/publish', async ({ request }) => {
      writes.push(await request.json())
      return HttpResponse.json({})
    }),
  )
  const user = userEvent.setup()
  renderApp('/account/quizzes')
  await user.click(await button('Опублікувати'))
  const form = await dialog()
  await user.selectOptions(form.getByRole('combobox'), 'public')
  const submit = form.getByText('Зберегти публікацію')
  await user.click(submit)
  expect(writes).toHaveLength(0)
  await user.click(form.getByRole('checkbox', { name: /Підтверджую/ }))
  await user.click(form.getByLabelText(/Дозволити копіювання/))
  await user.click(submit)
  await screen.findByText('Публікацію збережено.')
  expect(writes).toEqual([
    { revision: 4, visibility: 'public', confirmPublic: true, allowCopy: true },
  ])
})
test('остаточне видалення потребує згоди, активне проходження залишає квіз у кошику', async () => {
  library({ deletedAt: '2026-12-12T00:00:00Z' }, { active: 0, trashed: 1 })
  const remove = vi.fn(() =>
    HttpResponse.json(
      { title: 'This quiz still has dependent activity.' },
      { status: 409 },
    ),
  )
  server.use(http.delete('*/api/quizzes/:id/permanent', remove))
  const user = userEvent.setup()
  renderApp('/account/trash')
  await user.click(await button('Видалити назавжди'))
  const form = await dialog()
  const submit = form.getByRole('button', { name: 'Видалити назавжди' })
  await user.click(submit)
  expect(remove).not.toHaveBeenCalled()
  await user.click(form.getByRole('checkbox'))
  await user.click(submit)
  await form.findByText(/Є активні проходження/)
  expect(remove).toHaveBeenCalledOnce()
})
test.each([true, false])(
  'перевірка правил перед створенням запуску, наживо %s',
  async (live) => {
    library({ publishedId: version, hasUnpublishedChanges: false })
    const writes: unknown[] = []
    server.use(
      http.post('*/api/quizzes/:id/runs', async ({ request }) => {
        const check = new URL(request.url).searchParams.get('check')
        writes.push([check, await request.json()])
        return HttpResponse.json(
          check
            ? { id: version, warnings: ['guest-cookie-limit'] }
            : { run: { id, code: '002031', key: version, capacity: 20 } },
        )
      }),
    )
    const user = userEvent.setup()
    const { router } = renderApp('/account/quizzes')
    await user.click(await button('Запустити'))
    const form = await dialog()
    if (live) await user.click(form.getByLabelText('Наживо'))
    await user.click(form.getByText('Перевірити запуск'))
    await form.findByText(/очистивши cookie/)
    const data = {
      rules: {
        allowGuests: true,
        limit: 1,
        free: false,
        game: live,
        reveal: live ? 'question' : 'finish',
        showCounts: true,
        showPlace: true,
        showBoard: true,
        showStatistics: false,
        allowFinish: false,
        graceMinutes: 60,
      },
      ...(live
        ? { live: { individual: false, lateJoin: false, topFive: true } }
        : {}),
    }
    expect(writes).toEqual([['true', data]])
    await user.click(
      form.getByText(live ? 'Створити лобі' : 'Створити запрошення'),
    )
    if (live)
      await waitFor(() =>
        expect(router.state.location.pathname).toBe('/live/' + id),
      )
    else await form.findByText('002 031')
    expect(writes[1]).toEqual([null, { ...data, versionId: version }])
  },
)
test('повторна перевірка зберігає введені правила та вилучає несумісні таймери', async () => {
  library({ publishedId: version, hasUnpublishedChanges: false })
  const writes: unknown[] = []
  server.use(
    http.post('*/api/quizzes/:id/runs', async ({ request }) => {
      writes.push(await request.json())
      return HttpResponse.json({ id: version, warnings: [] })
    }),
  )
  const user = userEvent.setup()
  renderApp('/account/quizzes')
  await user.click(await button('Запустити'))
  const form = await dialog()
  await user.click(form.getByText('Спроби та доступ'))
  await user.click(form.getByLabelText('Необмежені спроби'))
  await user.click(form.getByText('Час і бали'))
  await user.type(form.getByLabelText('На кожне запитання, с'), '17')
  await user.type(form.getByLabelText('На весь квіз, с'), '0')
  await user.click(form.getByLabelText('Враховувати швидкість відповіді'))
  await user.click(form.getByText('Порядок запитань і відповідей'))
  await user.selectOptions(form.getByLabelText('Перемішувати відповіді'), 'no')
  await user.click(form.getByText('Перевірити запуск'))
  await user.click(await form.findByText('Змінити налаштування'))
  expect(writes[0]).toMatchObject({
    rules: {
      limit: null,
      game: true,
      overrides: { seconds: 17, totalSeconds: 0, shuffleAnswers: false },
    },
  })
  await user.click(form.getByLabelText('Вільна навігація між запитаннями'))
  await user.click(form.getByText('Перевірити запуск'))
  await form.findByText('Створити запрошення')
  expect(writes[1]).toMatchObject({
    rules: {
      limit: null,
      free: true,
      game: false,
      overrides: { totalSeconds: 0, shuffleAnswers: false },
    },
  })
  expect(writes[1]).not.toHaveProperty('rules.overrides.seconds')
})

test('медіатека захищає зайняті файли й очищає лише за підтвердженням', async () => {
  const clean = vi.fn(() => HttpResponse.json({ deleted: 1 }))
  server.use(
    http.get('*/api/media', () =>
      HttpResponse.json({
        ...page,
        ...usage,
        items: [
          {
            id,
            createdAt: '2026-12-12T00:00:00Z',
            sizeBytes: 1024,
            unusedSince: null,
          },
        ],
      }),
    ),
    http.post('*/api/media/cleanup', clean),
  )
  const user = userEvent.setup()
  renderApp('/account/media')
  await screen.findByText('Використовується')
  expect(
    screen.queryByRole('button', { name: /Видалити зображення/ }),
  ).not.toBeInTheDocument()
  await user.click(await button('Звільнити місце'))
  expect(clean).not.toHaveBeenCalled()
  await user.click((await dialog()).getByText('Видалити невикористані'))
  await screen.findByText(/Видалено зображень/)
  await waitFor(() => expect(clean).toHaveBeenCalledOnce())
})
test('обробка за замовчуванням без втрат, завеликий файл не надсилається', async () => {
  server.use(
    http.get('*/api/media', () =>
      HttpResponse.json({ ...page, ...usage, items: [], total: 0 }),
    ),
  )
  const upload = vi.spyOn(client, 'post').mockResolvedValue({ id })
  try {
    const user = userEvent.setup()
    renderApp('/account/media')
    await screen.findByText('Зображень поки немає.')
    await user.click(await button('Додати зображення'))
    const form = await dialog()
    const input = form.getByLabelText(/Зображення PNG/)
    const submit = form.getByText('Завантажити')
    const big = new File(['a'], 'test.png', { type: 'image/png' })
    Object.defineProperty(big, 'size', { value: 8388609 })
    await user.upload(input, big)
    expect(submit).toBeDisabled()
    expect(upload).not.toHaveBeenCalled()
    await user.upload(input, new File(['test'], 'a.png', { type: 'image/png' }))
    await user.click(submit)
    await screen.findByText(/Однакові файли/)
    expect(upload).toHaveBeenCalledWith(
      '/media?lossless=true',
      expect.any(FormData),
    )
    const data = upload.mock.calls[0][1]
    expect(data instanceof FormData && data.get('file')).toBeInstanceOf(File)
  } finally {
    upload.mockRestore()
  }
})
