import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import DailyTable from '../src/routes/admin/DailyTable'

test('річний звіт монтує тільки відкриту сторінку статистики', async () => {
  const user = userEvent.setup()
  const daily = Array.from({ length: 366 }, (_, i) => ({
    day: new Date(Date.UTC(2024, 0, i + 1)).toISOString().slice(0, 10),
    metrics: { started: i, completed: i },
  }))
  const { container } = render(<DailyTable daily={daily} />)
  expect(container.querySelectorAll('tr')).toHaveLength(0)
  const summary = screen.getByText('Спроби за днями')
  await user.click(summary)
  const table = await screen.findByRole('table')
  expect(within(table).getAllByRole('row')).toHaveLength(32)
  await user.click(screen.getByRole('button', { name: 'Далі' }))
  expect(screen.getByText('2024-02-01')).toBeVisible()
  expect(screen.queryByText('2024-01-01')).toBeNull()
  await user.click(summary)
  await screen.findByText('Спроби за днями')
  expect(container.querySelectorAll('tr')).toHaveLength(0)
})
