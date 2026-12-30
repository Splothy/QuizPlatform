import { useState } from 'react'
import { useGuestPreferences } from '../../app/usePreferences'
import { useBookmark } from '../api/quizzesApi'
import type { QuizListItem } from '../types/quiz'
import Dialog from './Dialog'
import Icon from './Icon'

type Props = {
  quiz: Pick<QuizListItem, 'id' | 'title' | 'bookmarked'>
  accountId: string | null
}

export default function BookmarkButton({ quiz, accountId }: Props) {
  const { bookmarks, toggleBookmark, consent, saveConsent } =
    useGuestPreferences()
  const [confirm, setConfirm] = useState(false)
  const saved = accountId ? quiz.bookmarked : bookmarks.includes(quiz.id)
  const action = useBookmark(accountId, quiz.id, toggleBookmark)
  const label = saved ? 'Вилучити із закладок' : 'Додати в закладки'
  return (
    <>
      <button
        type="button"
        className="icon-button bookmark"
        disabled={action.isPending}
        title={label}
        aria-label={label + ' · ' + quiz.title}
        aria-pressed={saved}
        onClick={() => {
          if (!accountId && !consent?.functional) setConfirm(true)
          else action.mutate(!saved)
        }}
      >
        <Icon name="bookmark" />
      </button>
      {confirm && (
        <Dialog
          title="Зберегти на пристрої?"
          onDismiss={() => setConfirm(false)}
        >
          <div className="dialog-form">
            <p>
              Дозволити Quiboo запам’ятовувати тему й гостьові закладки в цьому
              браузері? Їх можна видалити в налаштуваннях cookie.
            </p>
            <button
              className="button primary"
              onClick={() => {
                saveConsent({
                  functional: true,
                  analytics: consent?.analytics ?? false,
                })
                setConfirm(false)
                action.mutate(true)
              }}
            >
              Дозволити й зберегти
            </button>
            <button onClick={() => setConfirm(false)}>Скасувати</button>
          </div>
        </Dialog>
      )}
      {action.isError && (
        <Dialog title="Закладку не змінено" onDismiss={action.reset}>
          <p role="alert">{action.error.message}</p>
        </Dialog>
      )}
    </>
  )
}
