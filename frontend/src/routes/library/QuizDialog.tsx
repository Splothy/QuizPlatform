import PublishFields from './PublishFields'
import { lazy, Suspense, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import Dialog from '../../shared/components/Dialog'
import RequestError from '../../shared/components/RequestError'
import { useAccount } from '../account/useAccount'
import {
  libraryError,
  moveQuiz,
  previewQuery,
  publish,
  useRefreshLibrary,
  type Quiz,
  type Visibility,
} from './libraryApi'
import { ImageThumb } from './LibraryCommon'
import Launch from './Launch'

const Reports = lazy(() => import('../statistics/Reports'))
const labels = {
  publish: 'Публікація',
  preview: 'Перегляд',
  history: 'Версії й статистика',
  launch: 'Запуск квізу',
  trash: 'Перемістити в кошик',
  restore: 'Відновити квіз',
  permanent: 'Видалити назавжди',
}
const success = {
  publish: 'Публікацію збережено.',
  trash: 'Квіз у кошику. Відновити його можна протягом 24 годин.',
  restore: 'Квіз відновлено.',
  permanent: 'Квіз і результати остаточно видалено.',
}
const warnings = {
  trash:
    'Нові учасники не зможуть приєднатися. Квіз і результати можна відновити протягом 24 годин.',
  restore:
    'Квіз повернеться до бібліотеки з попередніми налаштуваннями видимості.',
  permanent:
    'Квіз, версії й результати всіх учасників буде видалено без можливості відновлення.',
}
type Props = {
  quiz: Quiz
  action: keyof typeof labels
  close: (message?: string) => void
}
export default function QuizDialog({ quiz, action, close }: Props) {
  const refresh = useRefreshLibrary()
  const [visibility, setVisibility] = useState<Visibility>(quiz.visibility)
  const [busy, setBusy] = useState(false)
  const change = useMutation({
    mutationFn: async (data: FormData) => {
      if (action === 'publish')
        await publish(quiz, visibility, data.has('copy'), data.has('confirm'))
      else if (
        action === 'trash' ||
        action === 'restore' ||
        action === 'permanent'
      )
        await moveQuiz(quiz.id, action)
      else throw new Error()
      return success[action]
    },
    gcTime: 0,
    onSuccess: async (message) => {
      await refresh(quiz.id)
      close(message)
    },
  })
  const pending = change.isPending || busy
  return (
    <Dialog
      title={labels[action]}
      onDismiss={() => {
        if (!pending) close()
      }}
    >
      <div className="dialog-form shelf-dialog">
        <strong>{quiz.title || 'Без назви'}</strong>
        {action === 'history' ? (
          <Suspense fallback={<p role="status">Завантаження звіту…</p>}>
            <Reports quiz={quiz} />
          </Suspense>
        ) : action === 'preview' ? (
          <Preview id={quiz.id} />
        ) : action === 'launch' ? (
          <Launch quiz={quiz} setBusy={setBusy} />
        ) : (
          <form
            onSubmit={(e) => {
              e.preventDefault()
              if (!pending) change.mutate(new FormData(e.currentTarget))
            }}
          >
            <fieldset disabled={pending} className="dialog-form">
              {action === 'publish' ? (
                <PublishFields
                  visibility={visibility}
                  setVisibility={setVisibility}
                  allowCopy={quiz.allowCopy}
                />
              ) : (
                <p>{warnings[action]}</p>
              )}
              {action === 'permanent' && (
                <label>
                  <input type="checkbox" required /> Розумію, що дані не
                  відновити
                </label>
              )}
              {change.error && <p role="alert">{libraryError(change.error)}</p>}
              <button className="button primary">
                {pending
                  ? 'Зачекай…'
                  : action === 'publish'
                    ? 'Зберегти публікацію'
                    : labels[action]}
              </button>
            </fieldset>
          </form>
        )}
      </div>
    </Dialog>
  )
}
export function Preview({ id }: { id: string }) {
  const { user } = useAccount()
  const query = useQuery(previewQuery(user.id, id))
  const [index, setIndex] = useState(0)
  if (query.isError)
    return (
      <RequestError error={query.error} onRetry={() => void query.refetch()} />
    )
  if (!query.data) return <p role="status">Завантаження…</p>
  const { questions, skipped, ready, total } = query.data
  const q = questions[index]
  return (
    <>
      <p>
        Готово {ready} з {total}.{' '}
        {skipped.length > 0 &&
          'Пропущено незавершені запитання № ' + skipped.join(', ') + '.'}
      </p>
      {q && (
        <>
          <div aria-live="polite" className="dialog-form">
            <h3>
              {q.number}. {q.text}
            </h3>
            {q.image && (
              <ImageThumb id={q.image.assetId} alt={q.image.alt ?? ''} />
            )}
            <p>
              {q.seconds ? q.seconds + ' с' : 'Без таймера'} ·{' '}
              {q.points ? q.points + ' балів' : 'Без оцінки'}
            </p>
            {q.type === 'text' && <p>Текстова відповідь</p>}
            {q.type === 'order' && <p>Розташуй у правильному порядку.</p>}
            {q.options?.map((o) => (
              <div className="preview-option" key={o.id}>
                {o.image && (
                  <ImageThumb id={o.image.assetId} alt={o.image.alt ?? ''} />
                )}
                {o.text}
              </div>
            ))}
            {q.matches && <p>Відповідності — {q.matches.join(', ')}</p>}
          </div>
          <div className="shelf-main">
            <button
              className="button secondary"
              disabled={index === 0}
              onClick={() => setIndex(index - 1)}
            >
              Назад
            </button>
            <button
              className="button primary"
              disabled={index + 1 === ready}
              onClick={() => setIndex(index + 1)}
            >
              Далі
            </button>
          </div>
        </>
      )}
    </>
  )
}
