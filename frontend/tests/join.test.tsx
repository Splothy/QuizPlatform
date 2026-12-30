import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { test, expect } from 'vitest'
import { account, server } from './api'
import { renderApp } from './app'
import { mergeLobby } from '../src/routes/join/lobbyConnection'
import { invitation } from '../src/routes/join/invite'

const id = '00000000-0000-4000-8000-000000000033'
const hat = '00000000-0000-4000-8000-000000000034'
const avatars = http.get('*/api/avatars', () =>
  HttpResponse.json({
    items: [
      {
        id: hat,
        enabled: true,
        kind: 'clothing',
        name: 'Кепка',
        assetKey: 'cap',
      },
      {
        id,
        enabled: false,
        kind: 'character',
        name: 'Гравець',
        assetKey: 'player',
      },
    ],
  }),
)

test('приймає лише повний код, ключ або локальне посилання', () => {
  expect(invitation(' 002 031 ')).toEqual({ code: '002031' })
  expect(invitation(window.location.origin + '/join#' + id)).toEqual({
    key: id,
  })
  for (const value of [
    '2031',
    '0020317',
    'https://example.org/join#' + id,
    '00a031',
  ])
    expect(invitation(value)).toBeNull()
})

test('гість переходить з головної до правил за кодом без створення спроби', async () => {
  const writes: unknown[] = []
  server.use(
    avatars,
    http.get(
      '*/api/auth/session',
      () => new HttpResponse(null, { status: 204 }),
    ),
    http.post('*/api/runs/join', async ({ request }) => {
      writes.push(await request.json())
      return HttpResponse.json({
        runId: id,
        key: id,
        versionId: id,
        questionCount: 1,
        title: 'Річки',
        description: 'Водойми',
        maxPoints: 100,
        remaining: 1,
        active: null,
        durationSeconds: 15,
        totalSeconds: 0,
        timers: [15],
        closesAt: '2027-01-01T12:00:00Z',
        votingClosed: false,
        rules: {
          free: false,
          limit: 1,
          game: true,
          reveal: 'finish',
          showBoard: true,
        },
      })
    }),
  )
  const user = userEvent.setup()
  renderApp()
  await user.click(screen.getByText('Приєднатись до гри'))
  await user.type(screen.getByLabelText('Код або посилання'), '002 031')
  await user.click(screen.getByText('Далі'))
  await user.type(await screen.findByLabelText('Ім’я у грі'), 'Яна')
  await user.click(await screen.findByLabelText('Кепка'))
  expect(writes).toHaveLength(0)
  await user.click(screen.getByText('Приєднатися'))
  await screen.findByText(/Спробу ще не розпочато/)
  expect(writes).toEqual([{ code: '002031', name: 'Яна', avatar: [hat] }])
})
test('ключ передається в тілі, замінене посилання можна виправити', async () => {
  const writes: unknown[] = []
  server.use(
    avatars,
    http.post('*/api/runs/join', async ({ request }) => {
      writes.push(await request.json())
      return new HttpResponse(null, { status: 404 })
    }),
  )
  const user = userEvent.setup()
  renderApp('/join#' + id)
  await user.click(await screen.findByText('Приєднатися'))
  await screen.findByText(/ведучий змінив код/)
  expect(writes).toEqual([{ key: id, name: 'Олена', avatar: [] }])
  await user.click(screen.getByText('Змінити'))
  expect(screen.getByLabelText('Код або посилання')).toHaveValue('')
})

test('закрита для гостей гра повертає після входу до запрошення без ключа у параметрах запиту', async () => {
  let active = false
  const denied = () => new HttpResponse(null, { status: 401 })
  server.use(
    avatars,
    http.get('*/api/auth/session', () =>
      active ? HttpResponse.json(account) : denied(),
    ),
    http.post('*/api/auth/login', () => {
      active = true
      return HttpResponse.json({ next: 'authenticated' })
    }),
    http.post('*/api/runs/join', denied),
  )
  const user = userEvent.setup()
  const { router } = renderApp('/join#' + id)
  await user.click(await screen.findByText('Приєднатися'))
  await user.click(await screen.findByText('Увійти й повернутися до гри'))
  await user.type(
    await screen.findByLabelText('Електронна пошта'),
    account.email,
  )
  expect(router.state.location.search).not.toContain(id)
  await user.type(screen.getByLabelText('Пароль'), 'Example-Password-2026')
  await user.click(screen.getByText('Увійти'))
  expect(await screen.findByLabelText('Ім’я у грі')).toHaveValue(
    account.nickname,
  )
  expect(router.state.location.hash).toBe('#' + id)
})

test('події лобі замінюють і видаляють учасників, старі редакції пропускаємо', () => {
  const seat = { id, name: 'Андрій', avatar: [] }
  const room = {
    runId: id,
    phase: 'lobby',
    title: 'Тест',
    revision: 3,
    lobby: [seat, { ...seat, id: hat }],
  }
  const delta = {
    runId: id,
    revision: 3,
    updated: [{ ...seat, name: 'Леся' }],
    removed: [hat],
  }
  expect(mergeLobby(room, delta).lobby).toEqual(delta.updated)
  expect(mergeLobby(room, { ...delta, revision: 2 })).toBe(room)
  expect(mergeLobby(room, { ...delta, runId: hat })).toBe(room)
})
