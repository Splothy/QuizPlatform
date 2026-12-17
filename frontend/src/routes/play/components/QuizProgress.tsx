import { useQuizSession } from '../../../shared/features/quiz-session/quizContext'

export default function QuizProgress() {
  const progress = useQuizSession(
    (session) =>
      session && { current: session.index + 1, total: session.order.length },
  )
  if (!progress) return null
  const { current, total } = progress
  return (
    <div className="game-progress">
      <span>
        Питання {current} з {total}
      </span>
      <progress aria-label="Поточне питання" max={total} value={current} />
    </div>
  )
}
