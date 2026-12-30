import { fireEvent, screen } from '@testing-library/react'
import { expect, test, vi } from 'vitest'
import { renderApp } from './app'
import * as catalog from '../src/routes/quizzes/useCatalog'

test('введення до паузи пошуку не перемальовує весь каталог', async () => {
  const renders = vi.spyOn(catalog, 'useCatalog')
  const { router } = renderApp()
  await screen.findByText('Основи React')
  const field = screen.getByRole('searchbox')
  renders.mockClear()
  const term = 'JavaScript'
  for (let i = 1; i <= term.length; i++) {
    fireEvent.change(field, { target: { value: term.slice(0, i) } })
  }
  expect(field).toHaveValue(term)
  expect(renders).toHaveBeenCalledTimes(0)
  expect(router.state.location.search).toBe('')
  renders.mockRestore()
  fireEvent.click(screen.getByRole('button', { name: 'Збережені квізи' }))
  const params = new URLSearchParams(router.state.location.search)
  expect(params.get('search')).toBe(term)
  expect(params.get('saved')).toBe('true')
})
