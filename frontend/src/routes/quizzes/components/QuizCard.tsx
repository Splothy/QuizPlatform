import { memo } from 'react'
import { Link } from 'react-router'
import Icon from '../../../shared/components/Icon'
import QuizMetadata from '../../../shared/components/QuizMetadata'
import type { QuizListItem } from '../../../shared/types/quiz'
import { getTopic } from '../../../shared/topics'

function QuizCard({ quiz }: { quiz: QuizListItem }) {
  const category = quiz.categories[0]?.name ?? 'Інше'

  return (
    <Link className="quiz-card" to={`/quizzes/${quiz.id}`}>
      <span className="cover">
        <img src={`/covers/${getTopic(category).cover}.svg`} alt="" />
        <span className="topic">{category}</span>
      </span>
      <span className="card-info">
        <span className="card-title">{quiz.title}</span>
        <QuizMetadata
          count={quiz.questionCount}
          seconds={quiz.settings.timeLimitSeconds}
        />
        <span className="card-arrow">
          <Icon name="right" />
        </span>
      </span>
    </Link>
  )
}

export default memo(QuizCard)
