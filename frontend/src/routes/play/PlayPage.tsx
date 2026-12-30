import { pageTitle } from '../../shared/brand'
import { Link, Navigate, useOutletContext } from 'react-router'
import type { QuizDetails } from '../quiz/previewQuery'
import Icon from '../../shared/components/Icon'
import QuizGame from './components/QuizGame'
import QuizProgress from './components/QuizProgress'
import './play.css'

export default function PlayPage() {
  const quiz = useOutletContext<QuizDetails>()
  if (!quiz.questions.length) return <Navigate to="/" replace />

  return (
    <div className="game">
      <title>{pageTitle(`Проходження · ${quiz.title}`)}</title>
      <Link className="back-link" to="/">
        <Icon name="back" />
        До каталогу
      </Link>
      <p>Перегляд чернетки · {quiz.title}</p>
      <QuizGame quiz={quiz} progress={<QuizProgress />} />
    </div>
  )
}
