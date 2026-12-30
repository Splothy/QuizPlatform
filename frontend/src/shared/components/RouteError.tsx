import { pageTitle } from '../brand'
import { Link, useRouteError } from 'react-router'
import { HttpError } from '../api/httpClient'

export default function RouteError() {
  const error = useRouteError()
  return (
    <main className="empty">
      <title>{pageTitle('Помилка сторінки')}</title>
      <h1>Не вдалося відкрити сторінку</h1>
      <p role="alert">
        {error instanceof HttpError
          ? error.message
          : 'Спробуйте оновити сторінку.'}
      </p>
      <button type="button" onClick={() => window.location.reload()}>
        Оновити сторінку
      </button>
      <p>
        <Link to="/">До каталогу</Link>
      </p>
    </main>
  )
}
