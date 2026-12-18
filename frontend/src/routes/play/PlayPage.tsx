import { Link, Navigate, useOutletContext } from 'react-router'
import type { QuizDetails } from '../../shared/types/quiz'
import Icon from '../../shared/components/Icon'
import QuizGame from './components/QuizGame'
import QuizProgress from './components/QuizProgress'
import './play.css'

export default function PlayPage() {
  const quiz = useOutletContext<QuizDetails>()
  if (!quiz.questions.length) return <Navigate to=".." replace />

  return (
    <div className="game">
      <title>{`Проходження · ${quiz.title} · QuizPlatform`}</title>
      <Link className="back-link" to="..">
        <Icon name="back" />
        {quiz.title}
      </Link>
      <QuizGame quiz={quiz} progress={<QuizProgress />} />
    </div>
  )
}
