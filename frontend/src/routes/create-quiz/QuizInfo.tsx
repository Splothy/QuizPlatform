import type { Category } from '../../shared/types/quiz'
import Icon from '../../shared/components/Icon'
import MediaPicker from '../library/MediaPicker'
import type { QuizDocument } from './quizSchema'
export default function QuizInfo({
  doc,
  categories,
  validate,
  patch,
  select,
}: {
  doc: QuizDocument
  categories: Category[]
  validate: boolean
  patch: (data: Partial<QuizDocument>) => void
  select: (id: string) => void
}) {
  const { questions } = doc
  return (
    <div className="editor-main editor-stack" id="work-area">
      <h2>Про квіз</h2>
      <label className="auth-field">
        Опис
        <textarea
          rows={4}
          maxLength={500}
          placeholder="Про що цей квіз?"
          aria-invalid={validate && !doc.description.trim()}
          value={doc.description}
          onChange={(e) => patch({ description: e.target.value })}
        />
      </label>
      {validate && !doc.description.trim() && (
        <p role="alert">Додай опис квізу.</p>
      )}
      <fieldset className="quiz-categories">
        <legend>Категорії · від 1 до 3</legend>
        {categories.map((c) => {
          const selected = doc.categoryIds.includes(c.id)
          return (
            <label key={c.id}>
              <input
                type="checkbox"
                checked={selected}
                disabled={!selected && doc.categoryIds.length >= 3}
                onChange={() =>
                  patch({
                    categoryIds: selected
                      ? doc.categoryIds.filter((id) => id !== c.id)
                      : [...doc.categoryIds, c.id],
                  })
                }
              />
              {c.name}
            </label>
          )
        })}
        {!categories.length && <p>Наразі немає доступних категорій.</p>}
      </fieldset>
      {validate && !doc.categoryIds.length && (
        <p role="alert">Вибери хоча б одну категорію.</p>
      )}
      <MediaPicker
        label="Обкладинка квізу"
        image={doc.cover}
        onChange={(cover) => patch({ cover })}
      />
      {questions.length ? (
        <button
          className="button secondary"
          onClick={() => select(questions[0].id)}
        >
          До запитань <Icon name="right" />
        </button>
      ) : (
        <p role="alert">Додай принаймні одне запитання.</p>
      )}
    </div>
  )
}
