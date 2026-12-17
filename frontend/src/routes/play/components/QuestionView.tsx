import Icon from '../../../shared/components/Icon'

type Props = {
  text: string
  answers: { id: string; text: string }[]
  locked: boolean
  selected: string | null | undefined
  correctId?: string
  last: boolean
  onAnswer: (id: string) => void
  onNext: () => void
}

function focusQuestion(node: HTMLHeadingElement | null) {
  node?.focus()
}

export default function QuestionView({
  text,
  answers,
  locked,
  selected,
  correctId,
  last,
  onAnswer,
  onNext,
}: Props) {
  const correct = answers.find((option) => option.id === correctId)

  return (
    <>
      <h1 tabIndex={-1} ref={focusQuestion}>
        {text}
      </h1>
      <div className="answer-grid">
        {answers.map((option, index) => {
          const chosen = selected === option.id
          return (
            <button
              key={option.id}
              type="button"
              className="answer"
              disabled={locked}
              onClick={() => onAnswer(option.id)}
              data-chosen={chosen}
              data-correct={option.id === correctId}
            >
              <span className="letter">{'АБВГ'[index]}</span>
              <span>
                {option.text}
                {chosen && <small>Ваш вибір</small>}
                {option.id === correctId && <small>Правильна відповідь</small>}
              </span>
            </button>
          )
        })}
      </div>
      <div className="game-actions">
        <p role="status">
          {locked &&
            (selected === null
              ? 'Час вийшов. Питання пропущено.'
              : !correct
                ? 'Відповідь прийнято.'
                : selected === correctId
                  ? 'Правильно!'
                  : 'Неправильно.')}
          {correct &&
            selected !== correctId &&
            ' Правильна відповідь — ' + correct.text}
        </p>
        {locked && (
          <button type="button" className="button primary" onClick={onNext}>
            {last ? 'Результат' : 'Наступне'} <Icon name="right" />
          </button>
        )}
      </div>
    </>
  )
}
