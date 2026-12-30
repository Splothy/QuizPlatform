import Icon from '../../shared/components/Icon'
import MediaPicker from '../library/MediaPicker'
import {
  kindSchema,
  kinds,
  move,
  newOption,
  newQuestion,
  type Kind,
  type Question,
  type Option,
} from './quizSchema'

const hints = {
  single: 'Познач одну правильну відповідь.',
  multiple: 'Познач усі правильні відповіді.',
  boolean: 'Познач правильне твердження.',
  order: 'Розташуй елементи в правильному порядку.',
  text: 'Достатньо збігу з однією з відповідей.',
  matching: 'Вкажи правильні пари. Праві частини мають бути різними.',
  poll: 'Запропонуй варіанти для голосування.',
}
type Props = { q: Question; update: (data: Partial<Question>) => void }
export default function QuestionFields({ q, update }: Props) {
  function changeType(type: Kind) {
    if (type === q.type) return
    const old = q.options ?? []
    const next = newQuestion(type)
    const reset =
      ['boolean', 'text'].includes(type) ||
      q.type === 'text' ||
      !old.some((o) => o.text || o.image || o.match || o.correct)
    const lose = reset
      ? old.some((o) => o.text || o.image || o.match) ||
        q.accepted?.some(Boolean)
      : old.some((o) => o.match)
    if (
      lose &&
      !window.confirm(
        'Зміна типу прибере несумісні відповіді або пари. Продовжити?',
      )
    )
      return
    const options = reset
      ? next.options
      : old.map((o) => ({
          ...o,
          correct:
            type === 'multiple'
              ? o.correct
              : type === 'single' && o === old.find((a) => a.correct),
          match: null,
        }))
    update({
      type,
      options,
      accepted: next.accepted,
      caseSensitive: false,
      anonymous: false,
      singleChoice: false,
    })
  }
  return (
    <>
      <div className="prompt-head">
        <label>
          <span className="sr-only">Тип запитання</span>
          <select
            value={q.type}
            onChange={(e) => changeType(kindSchema.parse(e.target.value))}
          >
            {Object.entries(kinds).map(([value, title]) => (
              <option key={value} value={value}>
                {title}
              </option>
            ))}
          </select>
        </label>
        <span>{q.text?.length ?? 0} / 1000</span>
      </div>
      <div className="prompt-paper">
        <textarea
          aria-label="Текст питання"
          rows={2}
          maxLength={1000}
          value={q.text ?? ''}
          placeholder="Введи запитання…"
          onChange={(e) => update({ text: e.target.value })}
        />
        <MediaPicker
          label="Зображення запитання"
          image={q.image}
          onChange={(image) => update({ image })}
        />
      </div>
      <div className="answer-heading">
        <h2>
          {q.type === 'text'
            ? 'Допустимі відповіді'
            : q.type === 'matching'
              ? 'Пари'
              : 'Відповіді'}
        </h2>
        <p>{hints[q.type]}</p>
      </div>
      {q.type === 'text' ? (
        <TextAnswers q={q} update={update} />
      ) : (
        <Options q={q} update={update} />
      )}
    </>
  )
}

function TextAnswers({ q, update }: Props) {
  const values = q.accepted?.length ? q.accepted : ['']
  return (
    <div className="editor-stack">
      {values.map((value, i) => (
        <div className="editor-row" key={i}>
          <label className="auth-field">
            <span className="sr-only">Допустима відповідь {i + 1}</span>
            <input
              placeholder={'Відповідь ' + (i + 1)}
              maxLength={512}
              value={value}
              onChange={(e) =>
                update({
                  accepted: values.map((v, j) =>
                    j === i ? e.target.value : v,
                  ),
                })
              }
            />
          </label>
          {values.length > 1 && (
            <button
              className="icon-button erase"
              aria-label={'Видалити відповідь ' + (i + 1)}
              onClick={() =>
                update({ accepted: values.filter((_, j) => j !== i) })
              }
            >
              <Icon name="close" />
            </button>
          )}
        </div>
      ))}
      {values.length < 6 && (
        <button
          className="add-answer"
          onClick={() => update({ accepted: [...values, ''] })}
        >
          <Icon name="plus" />
          Додати відповідь
        </button>
      )}
    </div>
  )
}
export function MoveButtons({
  index,
  count,
  label,
  onMove,
}: {
  index: number
  count: number
  label: string
  onMove: (to: number) => void
}) {
  return (
    <span className="move-buttons">
      <button
        disabled={index === 0}
        aria-label={'Перемістити ' + label + ' вгору'}
        onClick={() => onMove(index - 1)}
      >
        <Icon name="back" />
      </button>
      <button
        disabled={index === count - 1}
        aria-label={'Перемістити ' + label + ' вниз'}
        onClick={() => onMove(index + 1)}
      >
        <Icon name="right" />
      </button>
    </span>
  )
}

function Options({ q, update }: Props) {
  const options = q.options ?? []
  const fixed = q.type === 'boolean'
  const grade = fixed || q.type === 'multiple' || q.type === 'single'
  function replace(i: number, data: Partial<Option>) {
    update({
      options: options.map((o, j) =>
        i === j
          ? { ...o, ...data }
          : data.correct && q.type !== 'multiple'
            ? { ...o, correct: false }
            : o,
      ),
    })
  }
  return (
    <>
      <div className={'editor-options ' + q.type}>
        {options.map((o, i) => {
          const letter = 'АБВГДЕ'[i]
          return (
            <div className="answer-box" key={o.id}>
              <div className="answer-line">
                <span className="answer-letter">
                  {q.type === 'order' ? i + 1 : letter}
                </span>
                {fixed ? (
                  <strong>{o.text}</strong>
                ) : (
                  <textarea
                    aria-label={'Відповідь ' + letter}
                    maxLength={300}
                    rows={2}
                    value={o.text ?? ''}
                    placeholder={
                      q.type === 'matching'
                        ? 'Ліва частина'
                        : 'Варіант ' + letter
                    }
                    onChange={(e) => replace(i, { text: e.target.value })}
                  />
                )}
                {grade && (
                  <input
                    className="correct-answer"
                    type={q.type === 'multiple' ? 'checkbox' : 'radio'}
                    name="correct"
                    aria-label={'Правильна відповідь ' + letter}
                    checked={o.correct}
                    onChange={(e) => replace(i, { correct: e.target.checked })}
                  />
                )}
                {q.type === 'matching' && (
                  <>
                    <Icon name="right" />
                    <textarea
                      rows={2}
                      aria-label={'Пара ' + letter}
                      maxLength={300}
                      value={o.match ?? ''}
                      placeholder="Права частина"
                      onChange={(e) => replace(i, { match: e.target.value })}
                    />
                  </>
                )}
              </div>
              <div className="answer-tools">
                <MediaPicker
                  label={'Зображення ' + letter}
                  image={o.image}
                  onChange={(image) => replace(i, { image })}
                />
                {!fixed && (
                  <div>
                    <MoveButtons
                      label={'відповідь ' + letter}
                      count={options.length}
                      index={i}
                      onMove={(to) => update({ options: move(options, i, to) })}
                    />
                    {options.length > 2 && (
                      <button
                        className="erase"
                        aria-label={'Видалити відповідь ' + letter}
                        onClick={() =>
                          update({
                            options: options.filter((a) => a.id !== o.id),
                          })
                        }
                      >
                        <Icon name="close" />
                      </button>
                    )}
                  </div>
                )}
              </div>
            </div>
          )
        })}
      </div>
      {!fixed && options.length < 6 && (
        <button
          className="add-answer"
          onClick={() => update({ options: [...options, newOption()] })}
        >
          <Icon name="plus" />
          {q.type === 'matching' ? 'Додати пару' : 'Додати варіант'}
        </button>
      )}
    </>
  )
}
