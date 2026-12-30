import { useState } from 'react'
import Pagination from '../../shared/components/Pagination'

type Day = { day: string; metrics: Record<string, number | null> }
const pageSize = 31
const number = new Intl.NumberFormat('uk-UA')
function format(n: number | null | undefined) {
  return n == null ? '—' : number.format(n)
}

export default function DailyTable({ daily }: { daily: Day[] }) {
  const [open, setOpen] = useState(false)
  const [page, setPage] = useState(1)
  const pages = Math.ceil(daily.length / pageSize)
  const current = Math.min(page, Math.max(pages, 1))
  const rows = open
    ? daily.slice((current - 1) * pageSize, current * pageSize)
    : []
  return (
    <details onToggle={(e) => setOpen(e.currentTarget.open)}>
      <summary>Спроби за днями</summary>
      {open && (
        <>
          <table aria-label="Спроби за днями">
            <thead>
              <tr>
                <th>Дата</th>
                <th>Спроби</th>
                <th>Завершено</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((d) => (
                <tr key={d.day}>
                  <td>{d.day}</td>
                  <td>{format(d.metrics.started)}</td>
                  <td>{format(d.metrics.completed)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <Pagination
            label="Сторінки спроб за днями"
            page={current}
            pages={pages}
            onChange={setPage}
          />
        </>
      )}
    </details>
  )
}
