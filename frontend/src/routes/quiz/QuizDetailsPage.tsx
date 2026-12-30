import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useLocation, useParams } from 'react-router'
import { pageTitle } from '../../shared/brand'
import { sessionQuery } from '../../shared/api/accountApi'
import { categoriesQuery, quizQuery } from '../../shared/api/quizzesApi'
import { rulesQuery, type Rules } from '../../shared/api/publicationApi'
import { HttpError } from '../../shared/api/httpClient'
import NotFoundPage from '../../shared/components/NotFoundPage'
import RequestError from '../../shared/components/RequestError'
import QuizMetadata from '../../shared/components/QuizMetadata'
import Icon from '../../shared/components/Icon'
import BookmarkButton from '../../shared/components/BookmarkButton'
import { quizCover } from '../../shared/topics'
import type { QuizCardData, Category } from '../../shared/types/quiz'
import Leaderboard from './Leaderboard'
import StartAttempt from '../attempt/StartAttempt'
import ReportQuiz from './ReportQuiz'
import CopyQuiz from './CopyQuiz'
import './details.css'

export default function QuizDetailsPage() {
  const { quizId = '' } = useParams()
  const session = useQuery({ ...sessionQuery, staleTime: 60000 })
  const accountId = session.data?.id ?? null
  const card = useQuery({
    ...quizQuery(quizId, accountId),
    enabled: session.isSuccess,
  })
  const categories = useQuery(categoriesQuery)
  const rules = useQuery({
    ...rulesQuery(quizId, accountId),
    enabled: session.isSuccess,
  })
  if (session.isError)
    return (
      <RequestError error={session.error} onRetry={() => session.refetch()} />
    )
  if (card.isError) {
    if (
      card.error instanceof HttpError &&
      [400, 404].includes(card.error.status)
    )
      return <NotFoundPage title="Квіз не знайдено" />
    return <RequestError error={card.error} onRetry={() => card.refetch()} />
  }
  if (card.isPending)
    return (
      <p className="empty" role="status">
        Завантаження квізу…
      </p>
    )
  const quiz = card.data
  const topics =
    categories.data?.filter((c) => quiz.categoryIds.includes(c.id)) ?? []
  const privateQuiz = quiz.visibility === 'private'
  const current = rules.data?.versionId === quiz.versionId ? rules.data : null
  const login =
    '/login?' + new URLSearchParams({ redirectTo: '/quizzes/' + quizId })
  return (
    <>
      <title>{pageTitle(quiz.title)}</title>
      <Overview
        key={quizId + accountId}
        quiz={quiz}
        topics={topics}
        accountId={accountId}
        login={login}
      />
      {categories.isError && (
        <p role="alert">
          Теми недоступні.{' '}
          <button onClick={() => categories.refetch()}>
            Спробувати ще раз
          </button>
        </p>
      )}
      {privateQuiz ? (
        <p>Це приватний квіз. Для участі потрібне запрошення ведучого.</p>
      ) : rules.isPending ? (
        <p role="status">Завантаження правил…</p>
      ) : !current || rules.isError ? (
        <p role="alert">
          Не вдалося отримати актуальні правила.{' '}
          <button
            onClick={() => {
              void card.refetch()
              void rules.refetch()
            }}
          >
            Оновити
          </button>
        </p>
      ) : (
        <div className="quiz-sections">
          <section>
            <h2>
              <Icon name="cards" />
              Правила гри
            </h2>
            <PlayRules data={current} maximum={quiz.maxPoints} />
            <StartAttempt data={current} quizId={quizId} guest={!accountId} />
          </section>
          <section>
            <h2>
              <Icon name="trophy" />
              Рейтинг за 7 днів
            </h2>
            {!current.rules.showBoard ? (
              <p>Автор приховав рейтинг.</p>
            ) : !accountId ? (
              <p>
                <Link to={login}>Увійди в акаунт</Link>, щоб переглянути рейтинг
                і потрапити до нього.
              </p>
            ) : (
              <Leaderboard
                key={quizId + accountId}
                id={quizId}
                accountId={accountId}
              />
            )}
          </section>
        </div>
      )}
    </>
  )
}

function Overview({
  quiz,
  topics,
  accountId,
  login,
}: {
  quiz: QuizCardData
  topics: Category[]
  accountId: string | null
  login: string
}) {
  const [modal, setModal] = useState<'copy' | 'report' | null>(null)
  const close = () => setModal(null)
  const location = useLocation()
  const search =
    typeof location.state?.catalog === 'string' &&
    location.state.catalog.startsWith('?')
      ? location.state.catalog
      : ''
  const visible = quiz.visibility === 'public'
  const copyable = quiz.allowCopy && quiz.visibility !== 'private'
  const names = topics.map((c) => c.name)
  const cover = quizCover(quiz, names)
  return (
    <>
      <div className="quiz-navigation">
        <Link
          className="back-link"
          to={{ pathname: '/', search, hash: '#catalog' }}
        >
          <Icon name="back" />
          До каталогу
        </Link>
        {visible && accountId && (
          <button
            type="button"
            aria-haspopup="dialog"
            onClick={() => setModal('report')}
          >
            <Icon name="flag" />
            Поскаржитися
          </button>
        )}
      </div>
      <article className="quiz-details">
        <div className="detail-cover">
          <img
            key={cover}
            src={cover}
            fetchPriority="high"
            alt=""
            onError={(e) => {
              if (quiz.coverId && e.currentTarget.getAttribute('src') === cover)
                e.currentTarget.src = quizCover(
                  { ...quiz, coverId: null },
                  names,
                )
            }}
          />
        </div>
        <div className="detail-body">
          <div className="detail-topics">
            {topics.map((c) => (
              <Link
                key={c.id}
                to={'/?categoryId=' + encodeURIComponent(c.id) + '#catalog'}
              >
                {c.name}
              </Link>
            ))}
          </div>
          <h1>{quiz.title}</h1>
          <div className="byline">
            <span>
              <Icon name="user" />
              {quiz.nickname}
            </span>
            <QuizMetadata
              count={quiz.questionCount}
              seconds={quiz.durationSeconds}
            />
          </div>
          <p>{quiz.description}</p>
          {quiz.sourceTitle && (
            <p className="source">
              Оригінал ·{' '}
              {quiz.sourceId ? (
                <Link
                  to={'/quizzes/' + encodeURIComponent(quiz.sourceId)}
                  state={{ catalog: search }}
                >
                  {quiz.sourceTitle}
                </Link>
              ) : (
                quiz.sourceTitle
              )}{' '}
              · {quiz.sourceAuthor}
            </p>
          )}
          <div className="detail-actions">
            {copyable &&
              (accountId ? (
                <button
                  className="button primary"
                  aria-haspopup="dialog"
                  onClick={() => setModal('copy')}
                >
                  <Icon name="copy" />
                  Копіювати квіз
                </button>
              ) : (
                <Link className="button primary" to={login}>
                  <Icon name="copy" />
                  Увійти для копіювання
                </Link>
              ))}
            {visible && <BookmarkButton quiz={quiz} accountId={accountId} />}
          </div>
        </div>
      </article>
      {modal === 'copy' && <CopyQuiz id={quiz.id} close={close} />}
      {modal === 'report' && <ReportQuiz id={quiz.id} close={close} />}
    </>
  )
}

const reveal = {
  question: 'Після кожного питання',
  finish: 'Після завершення',
  closed: 'Після закриття доступу',
  never: 'Приховано',
}

function PlayRules({ data, maximum }: { data: Rules; maximum: number }) {
  const { rules, active, remaining, votingClosed } = data
  return (
    <>
      <dl className="play-rules">
        {rules.limit !== null && (
          <div>
            <dt>Базовий ліміт спроб</dt>
            <dd>{rules.limit}</dd>
          </div>
        )}
        <div>
          <dt>Доступно питань</dt>
          <dd>{data.questionCount}</dd>
        </div>
        <div>
          <dt>Залишилося спроб</dt>
          <dd>{remaining ?? 'Без обмежень'}</dd>
        </div>
        <div>
          <dt>Перехід між питаннями</dt>
          <dd>{rules.free ? 'Вільний' : 'Послідовний'}</dd>
        </div>
        {maximum > 0 && (
          <>
            <div>
              <dt>Максимум балів</dt>
              <dd>{maximum.toLocaleString('uk-UA')}</dd>
            </div>
            <div>
              <dt>Оцінювання</dt>
              <dd>{rules.game ? 'Точність і швидкість' : 'За правильністю'}</dd>
            </div>
            <div>
              <dt>Правильні відповіді</dt>
              <dd>{reveal[rules.reveal]}</dd>
            </div>
          </>
        )}
      </dl>
      <p>
        {active
          ? active.sameDevice
            ? 'На цьому пристрої є незавершена спроба.'
            : 'Спробу можна продовжити лише на пристрої, де її розпочато.'
          : votingClosed
            ? 'Голосування завершено.'
            : remaining === 0
              ? 'Усі спроби використано.'
              : 'Перегляд правил не витрачає спробу.'}
      </p>
    </>
  )
}
