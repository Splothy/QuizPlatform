import type { QuizListItem } from '../../../shared/types/quiz'
import QuizCard from './QuizCard'

export default function QuizList({ quizzes }: { quizzes: QuizListItem[] }) {
  return (
    <ul className="quiz-list">
      {quizzes.map((quiz) => (
        <li key={quiz.id}>
          <QuizCard quiz={quiz} />
        </li>
      ))}
    </ul>
  )
}
