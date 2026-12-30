import { lazy, Suspense, useState } from 'react'
import { Link } from 'react-router'
import { path, type Room } from './liveApi'
import Player from './Player'
import HostQuestion from './HostQuestion'

const Ranking = lazy(async () => ({
  default: (await import('../statistics/ScorePanel')).Ranking,
}))

export default function LiveResults({ room }: { room: Room }) {
  const { board, personal, host } = room
  const [full, setFull] = useState(false)
  const final = room.phase === 'finished'
  if (room.phase === 'cancelled')
    return (
      <div className="live-wait">
        <h1>Гру скасовано</h1>
        <p>Результати цієї гри не зараховано.</p>
        <Link
          to={host ? '/account/quizzes' : '/join'}
          className="button primary"
        >
          {host ? 'До моїх квізів' : 'Інша гра'}
        </Link>
      </div>
    )
  return (
    <>
      {final && (
        <h1>
          {room.thanks ? 'Дякуємо за участь в опитуванні!' : 'Гру завершено'}
        </h1>
      )}
      {personal && (
        <section className="live-personal" aria-live="polite">
          {personal.correct != null && (
            <strong>{personal.correct ? 'Правильно!' : 'Неправильно'}</strong>
          )}
          <b>
            {personal.points}
            {final ? ' з ' + personal.maximum : ''} балів
          </b>
          {personal.place != null && <span>Твоє місце — {personal.place}</span>}
          {personal.podium && <strong>Ти на п’єдесталі!</strong>}
          {personal.counts && (
            <span>
              Правильних {personal.counts.correct} · Неправильних{' '}
              {personal.counts.wrong}
            </span>
          )}
        </section>
      )}
      {board && (
        <>
          <h2>{final ? 'П’єдестал' : 'П’ятірка лідерів'}</h2>
          <ol className={final ? 'live-podium' : 'live-leaders'}>
            {board.map((p) => (
              <li key={p.place}>
                <Player cap={p.avatar.includes('cap')} />
                <strong>{p.name}</strong>
                <b>{p.points} балів</b>
                <span aria-label={'Місце ' + p.place}>{p.place}</span>
              </li>
            ))}
          </ol>
          {final && (
            <>
              <button
                className="button secondary"
                aria-expanded={full}
                onClick={() => setFull(!full)}
              >
                {full ? 'Згорнути рейтинг' : 'Повний рейтинг'}
              </button>
              {full && (
                <Suspense fallback="Завантаження…">
                  <Ranking
                    path={path(room.runId)}
                    user={room.seatId ?? 'host'}
                    catalog={false}
                  />
                </Suspense>
              )}
            </>
          )}
        </>
      )}
      {!final && !host && !board && !personal && (
        <div role="status" className="live-wait">
          <Player />
          <h1>Чекаємо на наступне запитання</h1>
        </div>
      )}
      {final && host && room.question && (
        <details className="live-last">
          <summary>Останнє запитання й розподіл відповідей</summary>
          <HostQuestion room={room} />
        </details>
      )}
      {final && (
        <div className="live-row">
          {room.resultId && (
            <Link
              className="button primary"
              to={'/attempts/' + room.resultId + '/result'}
            >
              Мій результат
            </Link>
          )}
          <Link
            className="button secondary"
            to={host ? '/account/quizzes' : '/join'}
          >
            {host ? 'До моїх квізів' : 'Інша гра'}
          </Link>
        </div>
      )}
    </>
  )
}
