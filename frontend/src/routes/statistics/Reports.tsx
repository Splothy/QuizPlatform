import { useState } from 'react'
import { Link } from 'react-router'
import { useIsFetching, useQuery, useQueryClient } from '@tanstack/react-query'
import Pagination from '../../shared/components/Pagination'
import { useAccount } from '../account/useAccount'
import { versionsQuery, type Quiz } from '../library/libraryApi'
import {
  date,
  elapsed,
  percent,
  distribution,
  reportQuery,
  size,
} from './resultsApi'
import { runsQuery, overviewQuery, type Run, type Person } from './ownerApi'
import DistributionList from './DistributionList'
import AttemptHistory from './AttemptHistory'
import ReportAction from './ReportAction'
import ScorePanel from './ScorePanel'
import './statistics.css'

type Source = Pick<Quiz, 'id' | 'publishedId'>

function Retry({ reload }: { reload: () => unknown }) {
  return (
    <p role="alert">
      Не вдалося завантажити звіт.{' '}
      <button type="button" onClick={() => void reload()}>
        Повторити
      </button>
    </p>
  )
}

function Participant({
  person: p,
  run,
  user,
}: {
  person: Person
  run?: Run
  user: string
}) {
  const [expanded, setExpanded] = useState(false)
  const [attempt, setAttempt] = useState('')
  const limit = run?.rules.limit
  return (
    <section className="stat-person">
      <button
        type="button"
        className="stat-trigger"
        aria-expanded={expanded}
        onClick={() => setExpanded(!expanded)}
      >
        <span>
          <strong>{p.name}</strong>
          {p.privateName && p.privateName !== p.name
            ? ' · ' + p.privateName
            : ''}
          <small>
            Варіант {p.variant} · Завершено {p.completed} із {p.started}{' '}
            розпочатих
          </small>
        </span>
        <b>
          {!p.completed
            ? 'Без результату'
            : p.maximum
              ? p.points + ' / ' + p.maximum
              : 'Без оцінки'}
        </b>
        <span aria-hidden="true">{expanded ? '−' : '+'}</span>
      </button>
      {expanded && (
        <div className="stat-stack">
          {!!p.completed && (
            <p>
              {p.maximum
                ? 'Найкраща спроба · Правильних ' +
                  p.correct +
                  ' · Неправильних ' +
                  p.incorrect
                : 'Час проходження'}{' '}
              · {elapsed(p.durationTicks / 10000)}
            </p>
          )}
          {run && !run.live && !run.catalog && limit != null && (
            <>
              <p>
                Спроб використано {p.started} із {limit + p.extra} · Додаткових{' '}
                {p.extra}
              </p>
              {limit + p.extra < 2147483647 && (
                <ReportAction
                  kind="extra"
                  run={run}
                  person={p.id}
                  extra={p.extra}
                />
              )}
            </>
          )}
          {!!p.completed &&
            (attempt ? (
              <>
                <button
                  type="button"
                  className="button secondary"
                  onClick={() => setAttempt('')}
                >
                  До списку спроб
                </button>
                <ScorePanel owner id={attempt} />
              </>
            ) : (
              <AttemptHistory
                user={user}
                participantId={p.id}
                bestAt={p.bestAt}
                inspect={setAttempt}
              />
            ))}
        </div>
      )}
    </section>
  )
}
function Questions({
  run,
  quiz,
  user,
}: {
  run: Run
  quiz: Source
  user: string
}) {
  const query = useQuery(
    reportQuery(user, '/runs/' + run.id + '/statistics', distribution),
  )
  if (query.isPending) return <p role="status">Завантаження розподілу…</p>
  if (query.isError) return <Retry reload={query.refetch} />
  return (
    <DistributionList
      data={query.data}
      closePoll={
        run.catalog && quiz.publishedId === run.versionId
          ? (question) => (
              <ReportAction kind="poll" quiz={quiz.id} question={question} />
            )
          : undefined
      }
    />
  )
}

function Overview({
  user,
  quiz,
  variant = 0,
  run,
}: {
  user: string
  quiz: Source
  variant?: number
  run?: Run
}) {
  const [page, setPage] = useState(1)
  const [questions, setQuestions] = useState(false)
  const query = useQuery(overviewQuery(user, quiz.id, page, variant, run?.id))
  if (query.isPending) return <p role="status">Завантаження результатів…</p>
  if (query.isError) return <Retry reload={query.refetch} />
  const { variants, participants, copyRuns, copyCompletions } = query.data
  const closed =
    !!run?.closesAt && Date.parse(run.closesAt) <= query.dataUpdatedAt
  return (
    <>
      {run && (
        <div className="stat-stack">
          <p>
            Варіант {run.variant} · Активних учасників {run.active}
            {run.closesAt &&
              (closed ? ' · Закрито ' : ' · Доступ до ') + date(run.closesAt)}
          </p>
          {!run.catalog && !run.live && !closed && (
            <ReportAction kind="close" run={run} />
          )}
        </div>
      )}
      {!variants.length && <p>Завершених проходжень ще немає.</p>}
      {!!variants.length && (
        <div className="stat-variants">
          {variants.map((v) => (
            <div key={v.variant}>
              <strong>Варіант {v.variant}</strong>
              <b>{v.average == null ? 'Без оцінки' : percent(v.average)}</b>
              <small>
                {v.average != null && 'Середній результат · '}Завершено{' '}
                {v.completions}
              </small>
            </div>
          ))}
        </div>
      )}
      {!run && !variant && (
        <p>
          У копіях квізу запусків {copyRuns}, проходжень {copyCompletions}.
        </p>
      )}
      {run && (!run.live || closed) && (
        <div className="stat-section">
          <button
            className="stat-trigger"
            type="button"
            aria-expanded={questions}
            onClick={() => setQuestions(!questions)}
          >
            Розподіл за запитаннями{' '}
            <span aria-hidden="true">{questions ? '−' : '+'}</span>
          </button>
          {questions && <Questions run={run} quiz={quiz} user={user} />}
        </div>
      )}
      <div>
        <h3>Учасники · {participants.total}</h3>
        {participants.items.map((p) => (
          <Participant
            key={p.id}
            user={user}
            person={p}
            run={closed ? undefined : run}
          />
        ))}
        <Pagination
          page={page}
          pages={Math.ceil(participants.total / size)}
          onChange={setPage}
          label="Сторінки учасників"
        />
      </div>
    </>
  )
}

function Versions({ quiz, user }: { quiz: Source; user: string }) {
  const [variant, setVariant] = useState(0)
  const versions = useQuery(versionsQuery(user, quiz.id))
  if (versions.isPending) return <p role="status">Завантаження версій…</p>
  if (versions.isError) return <Retry reload={versions.refetch} />
  return (
    <>
      <label className="auth-field">
        Варіант квізу
        <select
          value={variant}
          onChange={(e) => setVariant(Number(e.target.value))}
        >
          <option value={0}>Усі варіанти</option>
          {[...new Set(versions.data.map((v) => v.variant))].map((v) => (
            <option key={v} value={v}>
              Варіант {v}
            </option>
          ))}
        </select>
      </label>
      <details className="stat-section">
        <summary>Публікації</summary>
        {versions.data
          .filter((v) => !variant || variant === v.variant)
          .map((v) => (
            <p key={v.id}>
              <strong>
                Варіант {v.variant}
                {quiz.publishedId === v.id ? ' · Поточна версія' : ''}
              </strong>{' '}
              · {date(v.publishedAt)} · Запитань {v.questionCount} · Балів{' '}
              {v.maxPoints}
            </p>
          ))}
      </details>
      <Overview key={variant} variant={variant} user={user} quiz={quiz} />
    </>
  )
}

function Runs({ quiz, user }: { quiz: Source; user: string }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState('')
  const runs = useQuery(runsQuery(user, quiz.id, page))
  if (runs.isPending) return <p role="status">Завантаження запусків…</p>
  if (runs.isError) return <Retry reload={runs.refetch} />
  if (!runs.data.total) return <p>Запусків ще немає.</p>
  const run = runs.data.items.find((r) => r.id === selected)
  function label(r: Run) {
    return (
      (r.catalog ? 'Каталог' : r.live ? 'Наживо' : 'За запрошенням') +
      ' · ' +
      date(r.createdAt)
    )
  }
  return run ? (
    <>
      <button
        type="button"
        className="button secondary"
        onClick={() => setSelected('')}
      >
        До всіх запусків
      </button>
      <h3>{label(run)}</h3>
      {run.live && !run.closesAt && (
        <Link to={'/live/' + run.id} className="button primary">
          Повернутися до гри
        </Link>
      )}
      <Overview key={run.id} run={run} user={user} quiz={quiz} />
    </>
  ) : (
    <>
      <div>
        {runs.data.items.map((r) => (
          <button
            type="button"
            className="stat-trigger"
            key={r.id}
            onClick={() => setSelected(r.id)}
          >
            <span>
              <strong>{label(r)}</strong>
              <small>
                Варіант {r.variant} · Активних учасників {r.active}
              </small>
            </span>
            <span aria-hidden="true">→</span>
          </button>
        ))}
      </div>
      <Pagination
        page={page}
        pages={Math.ceil(runs.data.total / size)}
        onChange={setPage}
        label="Сторінки запусків"
      />
    </>
  )
}
export default function Reports({ quiz }: { quiz: Source }) {
  const { user } = useAccount()
  const client = useQueryClient()
  const filters = { queryKey: ['reports', user.id] }
  const fetching = useIsFetching(filters)
  const [runs, setRuns] = useState(false)
  return (
    <div className="owner-reports stat-stack">
      <div className="stat-actions">
        <button
          type="button"
          className="button secondary"
          aria-pressed={!runs}
          onClick={() => setRuns(false)}
        >
          За версіями
        </button>
        <button
          type="button"
          className="button secondary"
          aria-pressed={runs}
          onClick={() => setRuns(true)}
        >
          За запусками
        </button>
        <button
          type="button"
          className="button secondary"
          disabled={fetching > 0}
          onClick={() => void client.invalidateQueries(filters)}
        >
          Оновити звіт
        </button>
      </div>
      {runs ? (
        <Runs user={user.id} quiz={quiz} />
      ) : (
        <Versions user={user.id} quiz={quiz} />
      )}
    </div>
  )
}
