import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { leaderboardQuery } from '../../shared/api/publicationApi'
import Pagination from '../../shared/components/Pagination'

const number = new Intl.NumberFormat('uk-UA', { maximumFractionDigits: 2 })
export default function Leaderboard({
  id,
  accountId,
}: {
  id: string
  accountId: string
}) {
  const [page, setPage] = useState(1)
  const { data, isError, refetch } = useQuery(
    leaderboardQuery(id, accountId, page),
  )
  if (isError)
    return (
      <p role="alert">
        Рейтинг недоступний.{' '}
        <button onClick={() => refetch()}>Спробувати ще раз</button>
      </p>
    )
  if (!data) return <p role="status">Завантаження рейтингу…</p>
  if (!data.total)
    return <p>За останні 7 днів немає результатів зареєстрованих гравців.</p>
  return (
    <>
      <table className="leaderboard">
        <caption className="sr-only">
          Найкраща спроба кожного гравця за останні 7 днів серед усіх варіантів
          квізу
        </caption>
        <thead>
          <tr>
            <th scope="col">Місце</th>
            <th scope="col">Гравець</th>
            <th scope="col">Результат</th>
            <th scope="col">Час / пит.</th>
          </tr>
        </thead>
        <tbody>
          {data.items.map((row) => (
            <tr key={row.place}>
              <td>
                <span>{row.place}</span>
              </td>
              <th scope="row">{row.name}</th>
              <td title={row.points + ' / ' + row.maximum}>
                {number.format(row.percent)}%
              </td>
              <td>
                {row.averageMs === null
                  ? '—'
                  : number.format(row.averageMs / 1000) + ' с'}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <Pagination
        label="Сторінки рейтингу"
        page={data.pageNumber}
        pages={Math.ceil(data.total / data.pageSize)}
        onChange={setPage}
      />
    </>
  )
}
