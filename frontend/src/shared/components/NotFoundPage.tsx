import { pageTitle } from '../brand'
import { Link } from 'react-router'

export default function NotFoundPage({
  title = 'Сторінку не знайдено',
}: {
  title?: string
}) {
  return (
    <section className="empty">
      <title>{pageTitle(title)}</title>
      <p className="error-code">404</p>
      <h1>{title}</h1>
      <Link to="/">Повернутися до каталогу</Link>
    </section>
  )
}
