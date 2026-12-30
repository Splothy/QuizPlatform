import { Link, useParams } from 'react-router'
import { z } from 'zod'
import { pageTitle } from '../../shared/brand'
import NotFoundPage from '../../shared/components/NotFoundPage'
import ScorePanel from './ScorePanel'
export default function ResultPage() {
  const { attemptId } = useParams()
  const id = z.guid().safeParse(attemptId).data
  if (!id) return <NotFoundPage title="Спробу не знайдено" />
  return (
    <section className="stat-page stat-stack">
      <title>{pageTitle('Результат спроби')}</title>
      <h1>Результат спроби</h1>
      <ScorePanel id={id} key={id} />
      <Link className="button secondary" to="/#catalog">
        До каталогу
      </Link>
    </section>
  )
}
