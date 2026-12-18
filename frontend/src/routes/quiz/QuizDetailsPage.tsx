import { useEffect } from 'react'
import { Link, useOutletContext } from 'react-router'
import { useQuizDispatch } from '../../shared/features/quiz-session/quizContext'
import type { QuizDetails } from '../../shared/types/quiz'
import Icon from '../../shared/components/Icon'
import QuizMetadata from '../../shared/components/QuizMetadata'
import { getTopic } from '../../shared/topics'

export default function QuizDetailsPage() {
  const quiz = useOutletContext<QuizDetails>()
  const dispatch = useQuizDispatch()
  useEffect(() => {
    dispatch({ type: 'reset' })
  }, [dispatch])

  const { timeLimitSeconds, shuffleQuestions, showCorrectAnswers } =
    quiz.settings
  const topic = getTopic(quiz.categories[0]?.name ?? 'Інше')

  return (
    <>
      <title>{`${quiz.title} · QuizPlatform`}</title>
      <Link to="/" className="back-link">
        <Icon name="back" />
        До каталогу
      </Link>
      <article className="quiz-details">
        <img src={`/covers/${topic.cover}.svg`} alt="" />
        <div className="detail-body">
          <ul className="detail-topics" aria-label="Категорії">
            {quiz.categories.map((category) => (
              <li key={category.id}>{category.name}</li>
            ))}
          </ul>
          <h1>{quiz.title}</h1>
          <p>{quiz.description}</p>
          <QuizMetadata
            count={quiz.questions.length}
            seconds={timeLimitSeconds}
          />
          {quiz.questions.length === 0 ? (
            <p>Питань ще немає.</p>
          ) : (
            <>
              <dl>
                <div>
                  <dt>Порядок питань</dt>
                  <dd>{shuffleQuestions ? 'Випадковий' : 'За чергою'}</dd>
                </div>
                <div>
                  <dt>Показ правильних відповідей</dt>
                  <dd>{showCorrectAnswers ? 'Так' : 'Ні'}</dd>
                </div>
              </dl>
              <Link to="play" className="button primary start-quiz">
                <Icon name="play" /> Почати квіз
              </Link>
            </>
          )}
        </div>
      </article>
    </>
  )
}
