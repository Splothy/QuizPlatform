import { pageTitle } from '../../shared/brand'
import { Link, Navigate, useOutletContext } from 'react-router'
import type { QuizDetails } from '../quiz/previewQuery'
import { useQuizSession } from '../../shared/features/quiz-session/quizContext'
import Icon from '../../shared/components/Icon'

export default function ResultPage() {
  const quiz = useOutletContext<QuizDetails>()
  const answers = useQuizSession((session) =>
    session?.finished && session.quizId === quiz.id ? session.answers : null,
  )
  if (!answers) return <Navigate to="../play" replace />

  const total = quiz.questions.length
  const correct = quiz.questions.filter((question) =>
    question.answers.some(
      (answer) => answer.id === answers[question.id] && answer.isCorrect,
    ),
  ).length

  return (
    <section className="panel result">
      <title>{pageTitle(`Результат · ${quiz.title}`)}</title>
      <Icon name="trophy" />
      <h1
        tabIndex={-1}
        ref={(node) => {
          node?.focus()
        }}
      >
        Результат перегляду
      </h1>
      <p>{quiz.title}</p>
      <strong>{Math.round((correct / total) * 100)}%</strong>
      <p>
        Правильних відповідей — {correct} з {total}
      </p>
      <div className="result-actions">
        <Link className="button primary" to="../play" replace>
          Пройти ще раз
        </Link>
        <Link className="button secondary" to="/">
          До каталогу
        </Link>
      </div>
    </section>
  )
}
