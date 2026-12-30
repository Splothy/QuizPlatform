import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { renderApp } from './app'

test('тема і пошук без дозволу залишаються в пам’яті', async () => {
  const user = userEvent.setup()
  localStorage.setItem(
    'preferences.consent',
    '{"version":0,"functional":true,"analytics":true}',
  )
  localStorage.setItem('preferences.theme', 'dark')
  localStorage.setItem('quizzes.search', 'old')
  renderApp()
  const theme = screen.getByRole('button', { name: 'Темна тема' })
  expect(theme).toHaveAttribute('aria-pressed', 'false')
  await user.click(theme)
  await user.type(screen.getByRole('searchbox'), 'react')
  expect(theme).toHaveAttribute('aria-pressed', 'true')
  expect(localStorage.getItem('preferences.theme')).toBeNull()
  expect(localStorage.getItem('quizzes.search')).toBeNull()
  expect(screen.getByRole('button', { name: 'Тільки необхідні' })).toBeVisible()
})

test('дозвіл на тему не вмикає аналітику, відкликання прибирає тему', async () => {
  const user = userEvent.setup()
  renderApp()
  await user.click(screen.getByRole('button', { name: 'Темна тема' }))
  await user.click(screen.getByRole('button', { name: 'Налаштувати' }))
  const settings = within(screen.getByRole('dialog'))
  await user.click(settings.getByRole('switch', { name: /тему/ }))
  await user.click(settings.getByRole('button', { name: 'Зберегти вибір' }))
  expect(localStorage.getItem('preferences.theme')).toBe('dark')
  expect(
    JSON.parse(localStorage.getItem('preferences.consent') ?? 'null'),
  ).toEqual({ version: 2, functional: true, analytics: false })
  await user.click(screen.getByRole('button', { name: 'Налаштування cookie' }))
  await user.click(screen.getByRole('button', { name: 'Тільки необхідні' }))
  expect(localStorage.getItem('preferences.theme')).toBeNull()
})

test('відновлення теми за згодою та її відкликання з іншої вкладки', async () => {
  localStorage.setItem(
    'preferences.consent',
    '{"version":2,"functional":true,"analytics":false}',
  )
  localStorage.setItem('preferences.theme', 'dark')
  renderApp()
  const theme = screen.getByRole('button', { name: 'Темна тема' })
  expect(theme).toHaveAttribute('aria-pressed', 'true')
  act(() => {
    localStorage.clear()
    window.dispatchEvent(new StorageEvent('storage', { key: null }))
  })
  await userEvent.setup().click(theme)
  expect(localStorage.length).toBe(0)
  expect(screen.getByRole('button', { name: 'Налаштувати' })).toBeVisible()
})

test('з діалогу можна перейти до каталогу, а клавіша / фокусує поле пошуку', async () => {
  const user = userEvent.setup()
  renderApp()
  expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(
    'Хто швидше відповість?',
  )
  await user.click(screen.getByRole('button', { name: 'Приєднатись до гри' }))
  await user.keyboard('/')
  expect(screen.getByRole('searchbox')).not.toHaveFocus()
  await user.click(screen.getByRole('link', { name: 'Переглянути каталог' }))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(screen.getByRole('region', { name: 'Каталог квізів' })).toHaveFocus()
  await user.keyboard('/')
  expect(screen.getByRole('searchbox')).toHaveFocus()
})
