import { memo, useMemo } from 'react'
import type { Category, QuizListItem } from '../../../shared/types/quiz'
import BookmarkButton from '../../../shared/components/BookmarkButton'
import QuizCard from './QuizCard'

function QuizList({
  quizzes,
  categories,
  accountId,
}: {
  quizzes: QuizListItem[]
  categories: Category[]
  accountId: string | null
}) {
  const names = useMemo(
    () => new Map(categories.map((c) => [c.id, c.name])),
    [categories],
  )
  return (
    <ul className="quiz-list">
      {quizzes.map((quiz) => (
        <li key={quiz.id}>
          <QuizCard quiz={quiz} names={names} />
          <BookmarkButton quiz={quiz} accountId={accountId} />
        </li>
      ))}
    </ul>
  )
}
export default memo(QuizList)
