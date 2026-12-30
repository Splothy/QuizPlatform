import { lazy, Suspense, useState, useEffect, useCallback } from 'react'
import { Link, useParams, useLocation, useNavigate } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { pageTitle } from '../../shared/brand'
import { categoriesQuery } from '../../shared/api/quizzesApi'
import type { Category } from '../../shared/types/quiz'
import Icon from '../../shared/components/Icon'
import Dialog from '../../shared/components/Dialog'
import RequestError from '../../shared/components/RequestError'
import { useAccount } from '../account/useAccount'
import { mineQuery, useUploading } from '../library/libraryApi'
import QuizInfo from './QuizInfo'
import QuestionList from './QuestionList'
import ConflictDialog from './ConflictDialog'
import { editorQuery, useDraft, type Initial } from './useDraft'
import {
  move,
  newQuestion,
  type QuizDocument,
  type Question,
} from './quizSchema'
import QuestionFields, { MoveButtons } from './QuestionFields'
import { DefaultsPanel, QuestionRules } from './RulesPanel'
import '../login/auth.css'
import './create-quiz.css'

const Preview = lazy(() => import('./Preview'))
const Publication = lazy(() => import('./Publication'))
const Reports = lazy(() => import('../statistics/Reports'))

export default function CreateQuizPage() {
  const { user } = useAccount()
  const { quizId } = useParams()
  const location = useLocation()
  // Заміна адреси після першого POST не повинна перемонтувати активне поле.
  const [instance] = useState(() => crypto.randomUUID())
  const id = location.state?.editor === instance ? '' : (quizId ?? '')
  const draft = useQuery(editorQuery(user.id, id))
  const categories = useQuery(categoriesQuery)
  const library = useQuery({
    ...mineQuery(user.id, false, 1),
    refetchOnWindowFocus: false,
  })
  if (
    draft.isError ||
    (categories.isError && !categories.data) ||
    (library.isError && !library.data)
  )
    return (
      <RequestError
        error={draft.error ?? categories.error ?? library.error}
        onRetry={() => {
          if (draft.isError) void draft.refetch()
          if (categories.isError) void categories.refetch()
          if (library.isError) void library.refetch()
        }}
      />
    )
  if (!draft.data || !categories.data || !library.data)
    return <p role="status">Відкриваємо редактор…</p>
  const usage = library.data.usage
  if (
    !id &&
    !quizId &&
    !draft.data.local &&
    usage.active + usage.trashed >= usage.quizLimit
  )
    return (
      <section className="empty">
        <h1>Ліміт квізів вичерпано</h1>
        <p>До ліміту входять чернетки та кошик.</p>
        <Link to="/account/quizzes">Мої квізи</Link>
      </section>
    )
  return (
    <Editor
      key={id}
      initial={draft.data}
      categories={categories.data}
      limit={usage.questionLimit}
      instance={instance}
    />
  )
}
type Props = {
  initial: Initial
  categories: Category[]
  limit: number
  instance: string
}
type Popup = 'question' | 'all' | 'publish' | 'versions' | 'remove'

function Editor({ initial, categories, limit, instance }: Props) {
  const { user } = useAccount()
  const sync = useDraft(user.id, initial)
  const {
    document: doc,
    saved,
    change,
    offline,
    saving,
    conflict,
    dirty,
  } = sync
  const navigate = useNavigate()
  const { quizId } = useParams()
  const uploading = useUploading()
  const [active, setActive] = useState<string | null>(null)
  const [popup, setPopup] = useState<Popup>()
  const [waiting, setWaiting] = useState(false)
  const [message, setMessage] = useState('')
  const [validate, setValidate] = useState(false)
  const [later, setLater] = useState(false)
  const questions = doc.questions
  const index =
    active === null ? 0 : questions.findIndex((item) => item.id === active)
  const q = questions[index]
  const busy = waiting || uploading
  const missing =
    !doc.title.trim() ||
    !doc.description.trim() ||
    !doc.categoryIds.length ||
    !questions.length
  useEffect(() => {
    if (quizId && saved && saved.id !== quizId && !dirty)
      void navigate('/drafts/' + saved.id + '/edit', { replace: true })
    else if (!quizId && saved && !dirty)
      void navigate('/drafts/' + saved.id + '/edit', {
        replace: true,
        state: { editor: instance },
      })
  }, [quizId, saved, dirty, navigate, instance])

  function patch(data: Partial<QuizDocument>) {
    setMessage('')
    change({ ...doc, ...data })
  }
  function update(data: Partial<Question>) {
    patch({
      questions: questions.map((item) =>
        item.id === q.id ? { ...item, ...data } : item,
      ),
    })
  }
  const select = useCallback((id: string) => {
    setActive(id)
    requestAnimationFrame(() => {
      const area = window.document.getElementById('work-area')
      if (area && area.getBoundingClientRect().top < 0)
        area.scrollIntoView?.({ block: 'start' })
    })
  }, [])
  function add() {
    if (questions.length >= limit) return
    const item = newQuestion('single')
    patch({ questions: [...questions, item] })
    select(item.id)
    requestAnimationFrame(() =>
      window.document
        .getElementById('item-' + item.id)
        ?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' }),
    )
  }
  function remove() {
    const rest = questions.filter((item) => item.id !== q.id)
    patch({ questions: rest })
    select(rest[Math.min(index, rest.length - 1)]?.id ?? '')
    setPopup(undefined)
  }
  function jump(field: string) {
    const match = /^questions\[(\d+)\]/.exec(field)
    select(match ? (questions[Number(match[1])]?.id ?? '') : '')
    setPopup(undefined)
    setValidate(true)
    requestAnimationFrame(() => {
      const target =
        field === 'title'
          ? '#quiz-title'
          : field === 'categoryIds'
            ? '.quiz-categories input'
            : field === 'questions'
              ? '#add-question'
              : field === 'defaults'
                ? '.editor-rules input'
                : '#work-area textarea'
      window.document.querySelector<HTMLElement>(target)?.focus()
    })
  }
  async function open(action: 'question' | 'all' | 'publish') {
    if (busy || offline) return
    if (action === 'publish' && missing && !dirty && !saved) {
      jump(
        !doc.title.trim()
          ? 'title'
          : !doc.description.trim()
            ? 'description'
            : !doc.categoryIds.length
              ? 'categoryIds'
              : 'questions',
      )
      return
    }
    setWaiting(true)
    const result = await sync.save(true)
    setWaiting(false)
    if (result) setPopup(action)
  }
  function revisionChanged() {
    setPopup(undefined)
    void sync.conflictWithServer()
  }
  const close = () => setPopup(undefined)
  return (
    <section className="quiz-editor">
      <title>{pageTitle(doc.title.trim() || 'Створення квізу')}</title>
      <h1 className="sr-only">Редактор квізу</h1>
      <header className="editor-toolbar">
        <Link
          className="icon-button"
          aria-label="До моїх квізів"
          title="Мої квізи"
          to="/account/quizzes"
        >
          <Icon name="back" />
        </Link>
        <input
          id="quiz-title"
          aria-label="Назва квізу"
          aria-invalid={validate && !doc.title.trim()}
          aria-describedby={
            validate && !doc.title.trim() ? 'title-error' : undefined
          }
          value={doc.title}
          placeholder="Назва квізу"
          maxLength={150}
          disabled={busy || !!conflict}
          onChange={(e) => patch({ title: e.target.value })}
        />
        <span className="save-status" role="status">
          {!dirty && saved && !offline && !conflict && <Icon name="check" />}
          {sync.status}
        </span>
        <div className="editor-actions">
          <button
            disabled={busy || saving || !!conflict}
            onClick={() => void sync.save(true)}
          >
            Зберегти
          </button>
          <button
            className="button secondary"
            disabled={busy || offline || !!conflict}
            onClick={() => void open('all')}
          >
            <Icon name="eye" />
            Перегляд
          </button>
          <button
            className="button primary"
            disabled={busy || offline || !!conflict}
            onClick={() => void open('publish')}
          >
            Опублікувати
          </button>
        </div>
      </header>
      {validate && !doc.title.trim() && (
        <p id="title-error" role="alert">
          Вкажи назву квізу.
        </p>
      )}
      {sync.storageError && (
        <p className="backup-notice">
          Локальне збереження недоступне. Перед виходом дочекайся відповіді
          сервера.
        </p>
      )}
      {sync.error && (!conflict || later) && <p role="alert">{sync.error}</p>}
      {conflict && later && (
        <button className="button secondary" onClick={() => setLater(false)}>
          Вибрати версію, щоб продовжити
        </button>
      )}
      {message && (
        <p className="editor-success" role="status">
          {message} <Link to="/account/quizzes">Мої квізи</Link>
        </p>
      )}
      <fieldset disabled={busy || !!conflict} className="editor-workspace">
        <QuestionList
          questions={questions}
          selected={q?.id}
          select={select}
          limit={limit}
          add={add}
          history={saved?.publishedId ? () => setPopup('versions') : undefined}
        />{' '}
        {q ? (
          <>
            <div id="work-area" className="editor-main" key={q.id}>
              <div className="question-title">
                <h2>Запитання {index + 1}</h2>
                <MoveButtons
                  count={questions.length}
                  index={index}
                  label="запитання"
                  onMove={(to) => {
                    patch({ questions: move(questions, index, to) })
                    select(q.id)
                  }}
                />
                <button
                  className="icon-button erase"
                  aria-label="Видалити запитання"
                  onClick={() => setPopup('remove')}
                >
                  <Icon name="trash" />
                </button>
              </div>
              <QuestionFields q={q} update={update} />
              <button
                className="question-preview"
                disabled={offline}
                onClick={() => void open('question')}
              >
                <Icon name="eye" />
                Переглянути запитання
              </button>
            </div>
            <QuestionRules
              key={'rules-' + q.id}
              q={q}
              rules={doc.defaults}
              update={update}
              openDefaults={() => select('')}
            />
          </>
        ) : (
          <>
            <QuizInfo
              doc={doc}
              categories={categories}
              validate={validate}
              patch={patch}
              select={select}
            />{' '}
            <DefaultsPanel
              rules={doc.defaults}
              change={(defaults) => patch({ defaults })}
            />
          </>
        )}
      </fieldset>
      {conflict && !later && (
        <ConflictDialog
          conflict={conflict}
          doc={doc}
          error={sync.error}
          saving={saving}
          offline={offline}
          close={() => setLater(true)}
          choose={(choice) => {
            setActive(null)
            void sync.choose(choice)
          }}
        />
      )}
      {popup === 'remove' && (
        <Dialog title="Видалити запитання?" onDismiss={close}>
          <div className="dialog-form">
            <p>
              {index + 1}. {q?.text}
            </p>
            <button className="button primary" onClick={remove}>
              Видалити
            </button>
            <button onClick={close}>Скасувати</button>
          </div>
        </Dialog>
      )}
      {saved && popup && popup !== 'remove' && (
        <Suspense fallback={<p role="status">Завантаження…</p>}>
          {popup === 'publish' ? (
            <Publication
              draft={saved}
              jump={jump}
              close={close}
              onConflict={revisionChanged}
              done={(result) => {
                sync.accept(result)
                close()
                setMessage('Публікацію збережено.')
              }}
            />
          ) : (
            <Dialog
              title={
                popup === 'versions'
                  ? 'Історія версій'
                  : popup === 'question'
                    ? 'Перегляд запитання'
                    : 'Перегляд квізу'
              }
              onDismiss={close}
            >
              <div className="dialog-form shelf-dialog editor-preview">
                {popup === 'versions' ? (
                  <Reports quiz={saved} />
                ) : (
                  <Preview
                    id={saved.id}
                    revision={saved.revision}
                    questionId={popup === 'question' ? q?.id : undefined}
                    jump={jump}
                    onConflict={revisionChanged}
                  />
                )}
              </div>
            </Dialog>
          )}
        </Suspense>
      )}
    </section>
  )
}
