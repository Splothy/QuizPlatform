import { ZodError } from 'zod'
import { HttpError } from '../api/httpClient'

type Props = { error: unknown; onRetry: () => void }

export default function RequestError({ error, onRetry }: Props) {
  return (
    <section className="empty">
      <title>Не вдалося завантажити дані · QuizPlatform</title>
      <h1>Не вдалося завантажити дані</h1>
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
