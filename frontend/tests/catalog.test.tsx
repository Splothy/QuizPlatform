import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http, HttpResponse } from 'msw'
import { expect, test } from 'vitest'
import { quizzes, server, details } from './api'
import { renderApp } from './app'

test('каталог показує завантаження, потім фільтрує за назвою та категорією', async () => {
  const user = userEvent.setup()
  server.use(
    http.get('*/quizzes', async () => {
      await delay(30)
      return HttpResponse.json(quizzes)
    }),
  )
  renderApp()
  expect(screen.getByText('Завантаження каталогу…')).toBeVisible()
  expect(document.title).toBe('Каталог квізів · QuizPlatform')
  expect(await screen.findByText('Основи React')).toBeVisible()
  expect(screen.getByText('Столиці Європи')).toBeVisible()
  await user.type(screen.getByRole('searchbox'), 'react')
  expect(screen.queryByText('Столиці Європи')).not.toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Географія' }))
  expect(screen.getByText('Квізів не знайдено')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Очистити пошук' }))
  expect(screen.getByText('Столиці Європи')).toBeVisible()
  expect(screen.queryByText('Основи React')).not.toBeInTheDocument()
})

test('порожня відповідь API відрізняється від невдалого пошуку', async () => {
  server.use(http.get('*/quizzes', () => HttpResponse.json([])))
  renderApp()
  expect(await screen.findByText('У каталозі ще немає квізів')).toBeVisible()
})

test('одне натискання повторює невдалі запити каталогу', async () => {
  const user = userEvent.setup()
  server.use(
    http.get('*/quizzes', () => new HttpResponse(null, { status: 500 })),
    http.get('*/categories', () => new HttpResponse(null, { status: 500 })),
  )
  renderApp()
  expect(await screen.findByRole('alert')).toHaveTextContent('500')
  server.resetHandlers()
  await user.click(screen.getByRole('button', { name: 'Спробувати ще раз' }))
  expect(await screen.findByText('Основи React')).toBeVisible()
})

test('неправильна структура відповіді не потрапляє в каталог', async () => {
  server.use(http.get('*/quizzes', () => HttpResponse.json([{ id: 'broken' }])))
  renderApp()
  expect(await screen.findByRole('alert')).toHaveTextContent(
    'неочікуваному форматі',
  )
})

test('при зміні ID сторінка не показує деталі попереднього квізу', async () => {
  server.use(
    http.get('*/quizzes/europe', async () => {
      await delay(30)
      return HttpResponse.json({
        ...details,
        id: 'europe',
        title: 'Столиці Європи',
      })
    }),
  )
  const { router } = renderApp('/quizzes/react')
  await screen.findByRole('heading', { name: 'Основи React' })
  expect(document.title).toBe('Основи React · QuizPlatform')
  await act(async () => {
    await router.navigate('/quizzes/europe')
  })
  expect(screen.queryByText('Основи React')).not.toBeInTheDocument()
  expect(
    await screen.findByRole('heading', { name: 'Столиці Європи' }),
  ).toBeVisible()
  expect(document.title).toBe('Столиці Європи · QuizPlatform')
})

test('заголовок вкладки змінюється після повернення зі сторінки 404', async () => {
  const user = userEvent.setup()
  renderApp('/missing')
  expect(document.title).toBe('Сторінку не знайдено · QuizPlatform')
  await user.click(
    screen.getByRole('link', { name: 'Повернутися до каталогу' }),
  )
  await screen.findByText('Основи React')
  expect(document.title).toBe('Каталог квізів · QuizPlatform')
  expect(document.head.querySelectorAll('title')).toHaveLength(1)
})
