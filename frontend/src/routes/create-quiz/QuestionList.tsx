import { memo } from 'react'
import Icon from '../../shared/components/Icon'
import { kinds, type Question } from './quizSchema'
const QuestionLink = memo(function QuestionLink({
  item,
  number,
  current,
  select,
}: {
  item: Question
  number: number
  current: boolean
  select: (id: string) => void
}) {
  return (
    <button
      id={'item-' + item.id}
      className="editor-item"
      aria-current={current}
      onClick={() => select(item.id)}
    >
      <strong>{number}</strong>
      <span>
        {item.text?.trim() || 'Без тексту'}
        <small>{kinds[item.type]}</small>
      </span>
    </button>
  )
})

type Props = {
  questions: Question[]
  selected?: string
  limit: number
  select: (id: string) => void
  add: () => void
  history?: () => void
}
export default function QuestionList({
  questions,
  selected,
  limit,
  select,
  add,
  history,
}: Props) {
  return (
    <div className="editor-nav">
      <button
        className="quiz-info"
        aria-pressed={!selected}
        onClick={() => select('')}
      >
        <Icon name="filters" />
        Про квіз
      </button>
      <div className="editor-count">
        Запитання{' '}
        <strong>
          {questions.length} / {limit}
        </strong>
      </div>
      <div className="editor-list">
        {questions.map((item, i) => (
          <QuestionLink
            key={item.id}
            item={item}
            number={i + 1}
            current={item.id === selected}
            select={select}
          />
        ))}
      </div>
      <button
        id="add-question"
        className="button secondary"
        disabled={questions.length >= limit}
        onClick={add}
      >
        <Icon name="plus" />
        Додати запитання
      </button>
      {history && (
        <button className="version-link" onClick={history}>
          <Icon name="history" />
          Історія версій
        </button>
      )}
    </div>
  )
}
