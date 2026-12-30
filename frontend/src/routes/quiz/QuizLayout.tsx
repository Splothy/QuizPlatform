import { pageTitle } from '../../shared/brand'
import { useQuery } from '@tanstack/react-query'
import { Outlet, useParams } from 'react-router'
import { previewQuery } from './previewQuery'
import { HttpError } from '../../shared/api/httpClient'
import QuizProvider from '../../shared/features/quiz-session/QuizProvider'
import NotFoundPage from '../../shared/components/NotFoundPage'
import RequestError from '../../shared/components/RequestError'

export default function QuizLayout() {
  const { quizId = '' } = useParams()
  const request = useQuery(previewQuery(quizId))

  if (request.isPending)
    return (
      <p className="empty" role="status">
        <title>{pageTitle('Завантаження квізу')}</title>
        Завантаження квізу…
      </p>
    )
  if (request.isError) {
    const { error, refetch } = request
    if (
      error instanceof HttpError &&
      (error.status === 400 || error.status === 404)
    ) {
      return <NotFoundPage title="Квіз не знайдено" />
    }
    return <RequestError error={error} onRetry={() => refetch()} />
  }

  const quiz = request.data
  return (
    <QuizProvider key={quiz.id}>
      <Outlet context={quiz} />
    </QuizProvider>
  )
}
