import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { categoriesQuery } from '../../shared/api/quizzesApi'
import Icon from '../../shared/components/Icon'
import RequestError from '../../shared/components/RequestError'
import QuizForm from './components/QuizForm'
import './create-quiz.css'

export default function CreateQuizPage() {
  const request = useQuery(categoriesQuery)
  if (request.isError && !request.data) {
    return (
      <RequestError error={request.error} onRetry={() => request.refetch()} />
    )
  }
  return (
    <div className="editor">
      <title>Створення квізу · QuizPlatform</title>
      <Link to="/" className="back-link">
        <Icon name="back" />
        До каталогу
      </Link>
      <h1>Створення квізу</h1>
      {request.isPending && <p role="status">Завантаження категорій…</p>}
      {request.data &&
        (request.data.length ? (
          <QuizForm categories={request.data} />
        ) : (
          <p role="status">
            Щоб створити квіз, потрібна хоча б одна категорія. Поки що категорій
            немає.
          </p>
        ))}
    </div>
  )
}
