import { useFormContext } from 'react-hook-form'
import type { QuizFormValues } from '../quizSchema'

const letters = ['А', 'Б', 'В', 'Г']

type Props = { index: number; onRemove?: () => void }

export default function QuestionFields({ index, onRemove }: Props) {
  const {
    register,
    formState: { errors },
  } = useFormContext<QuizFormValues>()
  const error = errors.questions?.[index]
  const prefix = `questions.${index}` as const
  const id = `question-${index}`

  return (
    <section className="panel question-fields" aria-labelledby={id}>
      <div className="section-heading">
        <h2 id={id}>Питання {index + 1}</h2>
        {onRemove && (
          <button
            type="button"
            className="remove-question"
            onClick={onRemove}
            aria-label={`Видалити питання ${index + 1}`}
          >
            Видалити
          </button>
        )}
      </div>
      <label htmlFor={id + '-text'}>Текст питання</label>
      <input
        id={id + '-text'}
        {...register(`${prefix}.text`)}
        required
        aria-invalid={!!error?.text}
        aria-describedby={id + '-error'}
      />
      <p id={id + '-error'} className="field-error">
        {error?.text?.message}
      </p>
      <fieldset>
        <legend>Варіанти відповідей</legend>
        <p className="hint" id={id + '-help'}>
          Позначте кружечком одну правильну відповідь.
        </p>
        <div className="answer-fields">
          {letters.map((letter, i) => {
            const answerId = id + '-' + i
            const answerError = error?.answers?.[i]
            return (
              <div key={letter}>
                <div className="answer-field">
                  <label className="radio-option">
                    <input
                      type="radio"
                      value={String(i)}
                      {...register(`${prefix}.correct`)}
                      required
                      aria-invalid={!!error?.correct}
                      aria-describedby={id + '-help ' + id + '-correct-error'}
                    />
                    <span className="sr-only">Правильна відповідь </span>
                    {letter}
                  </label>
                  <label className="sr-only" htmlFor={answerId}>
                    Відповідь {letter}
                  </label>
                  <input
                    id={answerId}
                    placeholder={`Відповідь ${letter}`}
                    required
                    {...register(`${prefix}.answers.${i}`)}
                    aria-invalid={!!answerError}
                    aria-describedby={answerId + '-error'}
                  />
                </div>
                <p className="field-error" id={answerId + '-error'}>
                  {answerError?.message}
                </p>
              </div>
            )
          })}
        </div>
        <p className="field-error" id={id + '-correct-error'}>
          {error?.correct?.message}
        </p>
      </fieldset>
    </section>
  )
}
