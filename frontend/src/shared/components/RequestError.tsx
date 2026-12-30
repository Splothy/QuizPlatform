import { pageTitle } from '../brand'
import { ZodError } from 'zod'
import { HttpError } from '../api/httpClient'

type Props = { error: unknown; onRetry: () => void; inline?: boolean }

export default function RequestError({ error, onRetry, inline }: Props) {
  return (
    <section className="empty">
      {inline ? (
        <h3>Не вдалося завантажити каталог</h3>
      ) : (
        <>
          <title>{pageTitle('Не вдалося завантажити дані')}</title>
          <h1>Не вдалося завантажити дані</h1>
        </>
      )}
      <p role="alert">
        {error instanceof HttpError
          ? error.message
          : error instanceof ZodError
            ? 'Сервер повернув дані в неочікуваному форматі.'
            : 'Перевірте з’єднання з сервером.'}
      </p>
      <button type="button" onClick={onRetry}>
        Спробувати ще раз
      </button>
    </section>
  )
}
