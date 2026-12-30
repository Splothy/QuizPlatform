import './details.css'
import { Link } from 'react-router'
import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import {
  copyPreviewQuery,
  duplicate,
  type CopyPreview,
} from '../../shared/api/publicationApi'
import { HttpError } from '../../shared/api/httpClient'
import Dialog from '../../shared/components/Dialog'

type Props = { id: string; close: () => void }

export default function CopyQuiz({ id, close }: Props) {
  const preview = useQuery(copyPreviewQuery(id))
  return (
    <Dialog title="Копія квізу" onDismiss={close}>
      {preview.isError ? (
        <div className="dialog-form">
          <p role="alert">
            {preview.error instanceof HttpError && preview.error.status === 403
              ? 'Автор вимкнув копіювання.'
              : 'Не вдалося завантажити запитання.'}
          </p>
          <button
            className="button secondary"
            onClick={() => preview.refetch()}
          >
            Спробувати ще раз
          </button>
        </div>
      ) : preview.data ? (
        <Selection
          key={preview.data.versionId}
          preview={preview.data}
          id={id}
          close={close}
          reload={() => preview.refetch()}
        />
      ) : (
        <p role="status">Завантаження запитань…</p>
      )}
    </Dialog>
  )
}

function copyError(error: Error) {
  if (!(error instanceof HttpError))
    return 'Перевір з’єднання та бібліотеку перед повторною спробою.'
  switch (error.problem.title) {
    case 'Quiz quota reached, including trash.':
      return 'Досягнуто ліміту квізів. Чернетки й кошик теж займають місце.'
    case 'Publication changed.':
      return 'Автор оновив квіз. Онови список запитань.'
    case 'Select fewer questions.':
      return 'Ліміт змінився. Вибери менше запитань.'
    case 'Copying disabled.':
      return 'Автор вимкнув копіювання.'
    default:
      return error.message
  }
}

function Selection({
  id,
  preview,
  close,
  reload,
}: Props & { preview: CopyPreview; reload: () => void }) {
  const { questions, limit, versionId } = preview
  const [selected, setSelected] = useState(() =>
    questions.length <= limit ? questions.map((q) => q.id) : [],
  )
  const client = useQueryClient()
  const copy = useMutation({
    mutationFn: () => duplicate(id, versionId, selected),
    onSuccess: () =>
      client.invalidateQueries({ queryKey: ['quizzes', 'mine'] }),
    gcTime: 0,
  })
  if (copy.isSuccess)
    return (
      <div className="dialog-form">
        <p role="status">Приватну чернетку збережено у твоїй бібліотеці.</p>
        <Link
          className="button secondary"
          to="/account/quizzes"
          onClick={() => close()}
        >
          Мої квізи
        </Link>
        <button className="button primary" onClick={close}>
          Готово
        </button>
      </div>
    )
  const changed =
    copy.error instanceof HttpError &&
    copy.error.problem.title === 'Publication changed.'
  return (
    <div className="dialog-form">
      <p>
        Вибери запитання для приватної чернетки. Посилання на оригінал
        збережеться.
      </p>
      <div className="selection-count">
        <strong>
          Вибрано {selected.length} із {questions.length}
        </strong>
        <button
          disabled={copy.isPending}
          onClick={() =>
            setSelected(
              selected.length ? [] : questions.slice(0, limit).map((q) => q.id),
            )
          }
        >
          {selected.length
            ? 'Зняти вибір'
            : limit < questions.length
              ? 'Перші ' + limit
              : 'Вибрати всі'}
        </button>
      </div>
      {questions.length > limit && <p>Твій ліміт на один квіз — {limit}.</p>}
      <div className="copy-questions">
        {questions.map((q, index) => {
          const checked = selected.includes(q.id)
          return (
            <label key={q.id}>
              <input
                type="checkbox"
                checked={checked}
                disabled={
                  copy.isPending || (!checked && selected.length >= limit)
                }
                onChange={() =>
                  setSelected(
                    checked
                      ? selected.filter((v) => v !== q.id)
                      : [...selected, q.id],
                  )
                }
              />
              {index + 1}.{' '}
              {q.text || q.image?.alt || 'Запитання із зображенням'}
            </label>
          )
        })}
      </div>
      {copy.error && <p role="alert">{copyError(copy.error)}</p>}
      {changed ? (
        <button className="button primary" onClick={reload}>
          Оновити запитання
        </button>
      ) : (
        <button
          className="button primary"
          disabled={!selected.length || copy.isPending}
          onClick={() => copy.mutate()}
        >
          {copy.isPending ? 'Копіювання…' : 'Створити копію'}
        </button>
      )}
    </div>
  )
}
