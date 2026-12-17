import { useEffect } from 'react'
import { FormProvider, useFieldArray, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { Link } from 'react-router'
import { HttpError } from '../../../shared/api/httpClient'
import { useCreateQuiz } from '../../../shared/api/quizzesApi'
import type { Category } from '../../../shared/types/quiz'
import Icon from '../../../shared/components/Icon'
import {
  emptyQuestion,
  quizSchema,
  toRequest,
  type QuizFormValues,
} from '../quizSchema'
import QuestionFields from './QuestionFields'

export default function QuizForm({ categories }: { categories: Category[] }) {
  const form = useForm<QuizFormValues>({
    resolver: zodResolver(quizSchema),
    mode: 'onSubmit',
    defaultValues: {
      title: '',
      description: '',
      categoryIds: [],
      timeLimit: '',
      shuffleQuestions: false,
      showCorrectAnswers: true,
      questions: [emptyQuestion()],
    },
  })
  const {
    register,
    control,
    handleSubmit,
    setError,
    setFocus,
    formState: { errors },
  } = form
  const { fields, append, remove } = useFieldArray({
    control,
    name: 'questions',
  })

  const { mutateAsync, data: created, isPending } = useCreateQuiz()

  async function onValid(values: QuizFormValues) {
    if (isPending) return
    try {
      await mutateAsync(toRequest(values))
    } catch (error) {
      if (error instanceof HttpError && error.status === 409) {
        setError('title', {
          type: 'server',
          message: 'Квіз із такою назвою вже існує.',
        })
      } else if (error instanceof HttpError && error.status === 404) {
        setError('categoryIds', {
          type: 'server',
          message: 'Одна з категорій більше недоступна. Змініть вибір.',
        })
      } else {
        setError('root.server', {
          message:
            error instanceof HttpError && error.status === 400
              ? 'Сервер відхилив дані. Перевірте поля квізу.'
              : 'Не вдалося зберегти квіз. Спробуйте ще раз.',
        })
      }
    }
  }

  useEffect(() => {
    if (isPending) return
    if (errors.title?.type === 'server') setFocus('title')
    if (errors.categoryIds?.type === 'server') setFocus('categoryIds')
  }, [isPending, errors.title, errors.categoryIds, setFocus])

  if (created)
    return (
      <section className="panel saved">
        <h2
          tabIndex={-1}
          ref={(node) => {
            node?.focus()
          }}
        >
          Квіз створено!
        </h2>
        <Link className="button primary" to={`/quizzes/${created.id}`}>
          Відкрити квіз <Icon name="right" />
        </Link>
      </section>
    )

  return (
    <FormProvider {...form}>
      <form className="quiz-form" noValidate onSubmit={handleSubmit(onValid)}>
        <fieldset disabled={isPending}>
          <legend className="sr-only">Новий квіз</legend>
          <div className="editor-top">
            <section className="panel quiz-info">
              <h2>Про квіз</h2>
              <label htmlFor="title">Назва квізу</label>
              <input
                id="title"
                {...register('title')}
                required
                aria-invalid={!!errors.title}
                aria-describedby="title-error"
              />
              <p id="title-error" className="field-error" role="alert">
                {errors.title?.message}
              </p>
              <label htmlFor="description">Опис</label>
              <textarea
                id="description"
                rows={2}
                {...register('description')}
                required
                aria-invalid={!!errors.description}
                aria-describedby="description-error"
              />
              <p id="description-error" className="field-error">
                {errors.description?.message}
              </p>
              <fieldset>
                <legend>Категорії</legend>
                <div className="category-options">
                  {categories.map((category) => (
                    <label key={category.id}>
                      <input
                        type="checkbox"
                        {...register('categoryIds')}
                        value={category.id}
                        aria-invalid={!!errors.categoryIds}
                        aria-describedby="categories-error"
                      />
                      {category.name}
                    </label>
                  ))}
                </div>
                <p id="categories-error" className="field-error" role="alert">
                  {errors.categoryIds?.message}
                </p>
              </fieldset>
            </section>
            <section className="panel settings">
              <h2>Налаштування</h2>
              <label htmlFor="time">Час на питання, с</label>
              <input
                id="time"
                type="number"
                min="1"
                step="1"
                placeholder="Без таймера"
                {...register('timeLimit')}
                aria-invalid={!!errors.timeLimit}
                aria-describedby="time-hint time-error"
              />
              <p id="time-hint" className="hint">
                Залиште порожнім, щоб грати без таймера.
              </p>
              <p id="time-error" className="field-error">
                {errors.timeLimit?.message}
              </p>
              <label>
                <input type="checkbox" {...register('shuffleQuestions')} />
                Перемішувати питання
              </label>
              <label>
                <input type="checkbox" {...register('showCorrectAnswers')} />
                Показувати правильні відповіді
              </label>
            </section>
          </div>
          {fields.map((field, index) => (
            <QuestionFields
              key={field.id}
              index={index}
              onRemove={fields.length > 1 ? () => remove(index) : undefined}
            />
          ))}
          <p role="alert" className="field-error">
            {errors.root?.server?.message}
          </p>
          <div className="editor-actions">
            <button
              type="button"
              className="button secondary"
              onClick={() => append(emptyQuestion())}
            >
              <Icon name="plus" />
              Додати питання
            </button>
            <button
              className="button primary"
              type="submit"
              disabled={isPending}
            >
              {isPending ? 'Збереження…' : 'Створити квіз'}
            </button>
          </div>
        </fieldset>
      </form>
    </FormProvider>
  )
}
