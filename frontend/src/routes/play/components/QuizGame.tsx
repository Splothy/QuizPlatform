import { useEffect, useRef, type ReactNode } from 'react'
import { Navigate, useNavigate } from 'react-router'
import type { QuizDetails } from '../../../shared/types/quiz'
import {
  useQuizDispatch,
  useQuizSession,
} from '../../../shared/features/quiz-session/quizContext'
import QuestionView from './QuestionView'
import QuizTimer from './QuizTimer'

function questionOrder(quiz: QuizDetails) {
  const ids = quiz.questions.map((question) => question.id)
  if (quiz.settings.shuffleQuestions) {
    for (let i = ids.length - 1; i > 0; i--) {
      const j = Math.floor(Math.random() * (i + 1))
      const current = ids[i]
      ids[i] = ids[j]
      ids[j] = current
    }
  }
  return ids
}

function deadline(seconds: number | null) {
  return seconds === null ? null : Date.now() + seconds * 1000
}

type Props = { quiz: QuizDetails; progress: ReactNode }

export default function QuizGame({ quiz, progress }: Props) {
  const navigate = useNavigate()
  const dispatch = useQuizDispatch()
  const started = useRef(false)
  const limit = quiz.settings.timeLimitSeconds
  const current = useQuizSession((session) => {
    if (!session || session.finished) return null
    const questionId = session.order[session.index]
    return {
      questionId,
      selected: session.answers[questionId],
      deadline: session.deadline,
      last: session.index === session.order.length - 1,
    }
  })

  useEffect(() => {
    if (started.current) return
    started.current = true
    dispatch({
      type: 'started',
      quizId: quiz.id,
      order: questionOrder(quiz),
      deadline: deadline(limit),
    })
  }, [dispatch, quiz, limit])

  if (!current) return null
  const { questionId, selected, last } = current
  const question = quiz.questions.find((item) => item.id === questionId)
  if (!question) return <Navigate to=".." replace />
  const locked = selected !== undefined
  const correctId =
    locked && quiz.settings.showCorrectAnswers
      ? question.answers.find((answer) => answer.isCorrect)?.id
      : undefined

  function answer(answerId: string) {
    dispatch({ type: 'answered', questionId, answerId, at: Date.now() })
  }

  function advance() {
    dispatch({ type: 'next', questionId, deadline: deadline(limit) })
    if (last) navigate('../result', { replace: true })
  }

  return (
    <section className="panel game-panel">
      <div className="game-heading">
        {progress}
        {current.deadline !== null && !locked && (
          <QuizTimer
            key={questionId}
            deadline={current.deadline}
            onTimeout={() => dispatch({ type: 'skipped', questionId })}
          />
        )}
      </div>
      <QuestionView
        key={questionId}
        text={question.text}
        answers={question.answers}
        selected={selected}
        locked={locked}
        correctId={correctId}
        last={last}
        onAnswer={answer}
        onNext={advance}
      />
    </section>
  )
}
