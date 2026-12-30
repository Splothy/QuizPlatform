import { memo } from 'react'
import { Link, useLocation } from 'react-router'
import Icon from '../../../shared/components/Icon'
import QuizMetadata from '../../../shared/components/QuizMetadata'
import type { QuizListItem } from '../../../shared/types/quiz'
import { quizCover } from '../../../shared/topics'

function QuizCard({
  quiz,
  names,
}: {
  quiz: QuizListItem
  names: ReadonlyMap<string, string>
}) {
  const topics = quiz.categoryIds
    .map((id) => names.get(id))
    .filter((name) => name !== undefined)
  const { search } = useLocation()
  const cover = quizCover(quiz, topics)
  return (
    <Link
      state={{ catalog: search }}
      className="quiz-card"
      to={'/quizzes/' + encodeURIComponent(quiz.id)}
    >
      <img
        key={cover}
        className={cover === '/covers/movies.jpg' ? 'movies' : undefined}
        src={cover}
        width="720"
        height="400"
        loading="lazy"
        decoding="async"
        alt=""
        onError={(event) => {
          const image = event.currentTarget
          if (quiz.coverId && image.getAttribute('src') === cover)
            image.src = quizCover({ ...quiz, coverId: null }, topics)
          else image.hidden = true
        }}
      />
      <span className="card-popularity" title="Унікальні учасники за 7 днів">
        <Icon name="user" />
        {quiz.popularity}
        <span className="sr-only"> учасників за 7 днів</span>
      </span>
      <span className="card-info">
        <span className="topic">{topics.join(' · ') || 'Інше'}</span>
        <span className="card-title">{quiz.title}</span>
        <QuizMetadata
          count={quiz.questionCount}
          seconds={quiz.durationSeconds}
        />
      </span>
      <span className="card-arrow">
        <Icon name="play" />
      </span>
    </Link>
  )
}
export default memo(QuizCard)
