import { deadline } from './format'
import { lazy, Suspense, useState } from 'react'
import { z } from 'zod'
import { Link, useMatch, useSearchParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { useAccount } from '../account/useAccount'
import Pagination from '../../shared/components/Pagination'
import RequestError from '../../shared/components/RequestError'
import Icon from '../../shared/components/Icon'
import {
  mineQuery,
  type Quiz,
  type TrashAction,
  type Usage,
} from './libraryApi'
import { ImageThumb, LibraryHeader, Storage } from './LibraryCommon'
const QuizDialog = lazy(() => import('./QuizDialog'))

const CopyQuiz = lazy(() => import('../quiz/CopyQuiz'))
type Action =
  TrashAction | 'preview' | 'publish' | 'history' | 'launch' | 'copy'
const visibility = {
  public: 'Публічний',
  unlisted: 'За посиланням',
  private: 'Приватний',
}
function Limits({ usage }: { usage: Usage }) {
  const used = usage.active + usage.trashed
  return (
    <div className="shelf-limits">
      <div className="quota">
        <div>
          Квізи{' '}
          <strong>
            {used} з {usage.quizLimit}
          </strong>
        </div>
        <meter
          aria-label="Використано місць для квізів"
          min={0}
          max={Math.max(1, usage.quizLimit)}
          value={Math.min(used, usage.quizLimit)}
        />
        <p>
          У кошику {usage.trashed}. До {usage.questionLimit} запитань у квізі.
        </p>
      </div>
      <Storage {...usage} />
      {used >= usage.quizLimit && (
        <p role="status">
          Ліміт квізів вичерпано.{' '}
          {usage.trashed > 0 ? (
            <Link className="auth-text" to="/account/trash">
              Перейти до кошика
            </Link>
          ) : (
            'Місце звільниться після остаточного видалення квізу.'
          )}
        </p>
      )}
    </div>
  )
}
function Row({
  quiz: q,
  open,
  full,
}: {
  quiz: Quiz
  open: (action: Action) => void
  full: boolean
}) {
  const published = !!q.publishedId
  const ready = published && !q.isBlocked && !q.reviewRequestedAt
  const visible = ready && !q.isHidden && q.visibility !== 'private'
  const title = q.title || 'Без назви'
  const status = q.reviewRequestedAt
    ? 'На перевірці'
    : q.isBlocked
      ? 'Заблокований'
      : q.isHidden
        ? 'Прихований'
        : published
          ? visibility[q.visibility]
          : 'Чернетка'
  return (
    <li className="shelf-row">
      <div className={'shelf-cover' + (published ? ' published' : '')}>
        {q.coverId ? (
          <ImageThumb id={q.coverId} alt="" />
        ) : (
          <Icon name={published ? 'cards' : 'edit'} />
        )}
      </div>
      <div className="shelf-info">
        <div className="shelf-meta">
          <strong>{status}</strong>
          <span>Запитань {q.questionCount}</span>
        </div>
        <h2>
          {visible && !q.deletedAt ? (
            <Link to={'/quizzes/' + q.id}>{title}</Link>
          ) : (
            title
          )}
        </h2>
        {published && q.hasUnpublishedChanges && <p>Є неопубліковані зміни</p>}
        {q.sourceTitle && (
          <p>
            Копія «
            {q.sourceId ? (
              <Link className="auth-text" to={'/quizzes/' + q.sourceId}>
                {q.sourceTitle}
              </Link>
            ) : (
              q.sourceTitle
            )}
            » · {q.sourceAuthor}
          </p>
        )}
        {q.deletedAt && <p>Відновлення до {deadline(q.deletedAt)}</p>}
      </div>
      {q.deletedAt ? (
        <div className="shelf-tools">
          <button onClick={() => open('restore')}>Відновити</button>
          <button className="erase" onClick={() => open('permanent')}>
            Видалити назавжди
          </button>
        </div>
      ) : (
        <>
          <div className="shelf-main">
            {!q.reviewRequestedAt && (
              <Link
                className="button secondary"
                to={'/drafts/' + q.id + '/edit'}
              >
                Редагувати
              </Link>
            )}
            {ready ? (
              <button className="button primary" onClick={() => open('launch')}>
                <Icon name="play" />
                Запустити
              </button>
            ) : (
              !published &&
              !q.isBlocked &&
              !q.reviewRequestedAt && (
                <button
                  className="button primary"
                  onClick={() => open('publish')}
                >
                  Опублікувати
                </button>
              )
            )}
          </div>
          <div className="shelf-tools">
            <button onClick={() => open('preview')}>
              <Icon name="eye" />
              Перегляд
            </button>
            {ready && (
              <button onClick={() => open('publish')}>
                {q.hasUnpublishedChanges ? 'Опублікувати зміни' : 'Видимість'}
              </button>
            )}
            {published && (
              <button onClick={() => open('history')}>
                Версії й статистика
              </button>
            )}
            {visible && q.allowCopy && (
              <button disabled={full} onClick={() => open('copy')}>
                Копіювати
              </button>
            )}
            {!q.reviewRequestedAt && (
              <button className="erase" onClick={() => open('trash')}>
                У кошик
              </button>
            )}
          </div>
        </>
      )}
    </li>
  )
}
export default function LibraryPage() {
  const trash = !!useMatch('/account/trash')
  const [params] = useSearchParams()
  const quizId = z.guid().safeParse(params.get('quizId')).data
  return <Shelf key={String(trash) + quizId} trash={trash} quizId={quizId} />
}
function Shelf({ trash, quizId }: { trash: boolean; quizId?: string }) {
  const { user } = useAccount()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [active, setActive] = useState<{ quiz: Quiz; action: Action }>()
  const [message, setMessage] = useState('')
  const query = useQuery(mineQuery(user.id, trash, page, search, quizId))
  const { data } = query
  const full =
    !data || data.usage.active + data.usage.trashed >= data.usage.quizLimit
  function close(message = '') {
    setActive(undefined)
    setMessage(message)
  }
  return (
    <>
      <LibraryHeader folder={trash ? 'trash' : 'quizzes'}>
        {!trash &&
          (full ? (
            <button className="button primary" disabled>
              <Icon name="plus" />
              Створити квіз
            </button>
          ) : (
            <Link className="button primary" to="/quizzes/new">
              <Icon name="plus" />
              Створити квіз
            </Link>
          ))}
      </LibraryHeader>
      {trash && (
        <p className="shelf-note">
          Квіз залишається в кошику 24 години й займає місце. Потім він
          видаляється разом із результатами.
        </p>
      )}
      {data && <Limits usage={data.usage} />}
      {quizId ? (
        <p className="shelf-note">
          <Link to={trash ? '/account/trash' : '/account/quizzes'}>
            {trash ? 'Показати весь кошик' : 'Показати всі мої квізи'}
          </Link>
        </p>
      ) : (
        <form
          className="shelf-search"
          onSubmit={(e) => {
            e.preventDefault()
            setSearch(
              String(new FormData(e.currentTarget).get('search') ?? '').trim(),
            )
            setPage(1)
            setMessage('')
          }}
        >
          <input
            type="search"
            name="search"
            maxLength={255}
            placeholder="Пошук за назвою"
            aria-label="Пошук за назвою"
            onChange={(e) => {
              if (!e.target.value && search) {
                setSearch('')
                setPage(1)
              }
            }}
          />
          <button aria-label="Знайти квіз">
            <Icon name="search" />
          </button>
        </form>
      )}
      {message && (
        <p role="status" className="shelf-note">
          {message}
        </p>
      )}
      {query.isPending ? (
        <p role="status">Завантаження бібліотеки…</p>
      ) : query.isError ? (
        <RequestError
          error={query.error}
          onRetry={() => void query.refetch()}
        />
      ) : (
        <>
          {query.data.items.length ? (
            <ul className="shelf-list">
              {query.data.items.map((quiz) => (
                <Row
                  key={quiz.id}
                  quiz={quiz}
                  full={full}
                  open={(action) => {
                    setMessage('')
                    setActive({ quiz, action })
                  }}
                />
              ))}
            </ul>
          ) : (
            <p className="shelf-note">
              {quizId
                ? 'Квіз більше не доступний у цьому розділі.'
                : page > 1
                  ? 'На цій сторінці немає квізів.'
                  : search
                    ? 'За цією назвою квізів не знайдено.'
                    : trash
                      ? 'Кошик порожній.'
                      : 'У тебе ще немає власних квізів.'}
            </p>
          )}
          <Pagination
            page={page}
            pages={Math.ceil(query.data.total / query.data.pageSize)}
            onChange={setPage}
            label="Сторінки бібліотеки"
          />
        </>
      )}
      {active && (
        <Suspense fallback={<p role="status">Завантаження…</p>}>
          {active.action === 'copy' ? (
            <CopyQuiz id={active.quiz.id} close={() => close()} />
          ) : (
            <QuizDialog
              quiz={active.quiz}
              action={active.action}
              close={close}
            />
          )}
        </Suspense>
      )}
    </>
  )
}
