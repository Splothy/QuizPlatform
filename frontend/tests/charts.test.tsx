import { fireEvent, render, screen } from '@testing-library/react'
import { test, expect } from 'vitest'
import { ActivityChart, HourChart } from '../src/routes/admin/Charts'

test('графік впорядковує дні, перемикає показники й надає значення з клавіатури', () => {
  render(
    <ActivityChart
      daily={[
        { day: '2026-08-02', metrics: { started: 5, completed: 2 } },
        { day: '2026-08-01', metrics: { started: 10, completed: 4 } },
      ]}
    />,
  )
  const range = screen.getByRole('slider', { name: 'Розпочаті спроби' })
  expect(range).toHaveAttribute('aria-valuetext', expect.stringMatching(/· 5$/))
  fireEvent.change(range, { target: { value: '0' } })
  expect(range).toHaveAttribute(
    'aria-valuetext',
    expect.stringMatching(/· 10$/),
  )
  fireEvent.change(screen.getByRole('combobox'), {
    target: { value: 'completed' },
  })
  expect(
    screen.getByRole('slider', { name: 'Завершені спроби' }),
  ).toHaveAttribute('aria-valuetext', expect.stringMatching(/· 4$/))
})

test('години без ігор мають нуль, графік починається з години найбільшої активності', () => {
  render(
    <HourChart
      hours={[
        { hour: 12, games: 3 },
        { hour: 7, games: 9 },
      ]}
    />,
  )
  const field = screen.getByRole('slider')
  expect(field).toHaveAttribute('aria-valuetext', '07:00 · 9')
  fireEvent.change(field, { target: { value: '23' } })
  expect(field).toHaveAttribute('aria-valuetext', '23:00 · 0')
})

test('порожні звіти та один день не створюють невалідних координат', () => {
  const { rerender, container } = render(<ActivityChart daily={[]} />)
  expect(screen.getByText(/немає активності/)).toBeVisible()
  rerender(
    <ActivityChart daily={[{ day: '2026-08-01', metrics: { started: 3 } }]} />,
  )
  expect(screen.queryByRole('slider')).toBeNull()
  expect(container.innerHTML).not.toMatch(/NaN|Infinity/)
})
