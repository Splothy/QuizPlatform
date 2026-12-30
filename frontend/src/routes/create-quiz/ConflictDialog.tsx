import Dialog from '../../shared/components/Dialog'
import type { QuizDocument } from './quizSchema'
import type { useDraft } from './useDraft'
type Sync = ReturnType<typeof useDraft>
type Props = Pick<Sync, 'error' | 'saving' | 'offline'> & {
  conflict: NonNullable<Sync['conflict']>
  doc: QuizDocument
  close: () => void
  choose: (v: Parameters<Sync['choose']>[0]) => void
}
function Differences({
  local,
  remote,
}: {
  local: QuizDocument
  remote: QuizDocument
}) {
  const changed = Array.from(
    { length: Math.max(local.questions.length, remote.questions.length) },
    (_, i) => i,
  ).filter(
    (i) =>
      JSON.stringify(local.questions[i]) !==
      JSON.stringify(remote.questions[i]),
  )
  return (
    <>
      {JSON.stringify(local.defaults) !== JSON.stringify(remote.defaults) && (
        <p>Відрізняються типові правила квізу.</p>
      )}
      {!!changed.length && (
        <details>
          <summary>Різні запитання · {changed.length}</summary>
          {changed.map((i) => (
            <p key={i}>
              <strong>№ {i + 1}</strong>
              <br />
              На пристрої · {local.questions[i]?.text || '—'}
              <br />
              На сервері · {remote.questions[i]?.text || '—'}
            </p>
          ))}
        </details>
      )}
    </>
  )
}
export default function ConflictDialog({
  conflict,
  doc,
  error,
  saving,
  offline,
  close,
  choose,
}: Props) {
  const local = conflict.backup?.document ?? doc
  return (
    <Dialog
      title={
        conflict.backup ? 'Знайдено локальну чернетку' : 'Чернетку змінено'
      }
      onDismiss={() => {
        if (!saving) close()
      }}
    >
      <div className="dialog-form">
        <p>
          {conflict.server
            ? 'Вибери, яку версію залишити, або збережи обидві.'
            : 'Віднови незбережений квіз або почни заново.'}
        </p>
        {error && <p role="alert">{error}</p>}
        <p>
          На пристрої · {local.title || 'Без назви'}
          <br />
          {local.description}
        </p>
        {conflict.server && (
          <p>
            На сервері · {conflict.server.document.title} · Ревізія{' '}
            {conflict.server.revision}
            <br />
            {conflict.server.document.description}
          </p>
        )}
        {conflict.server && (
          <Differences local={local} remote={conflict.server.document} />
        )}
        <button
          className="button primary"
          disabled={saving}
          onClick={() => {
            choose('local')
          }}
        >
          Зберегти мою версію
        </button>
        <button
          className="button secondary"
          disabled={saving}
          onClick={() => {
            choose('server')
          }}
        >
          {conflict.server ? 'Завантажити серверну версію' : 'Почати заново'}
        </button>
        {conflict.server && (
          <button
            className="button secondary"
            disabled={saving || offline}
            onClick={() => choose('copy')}
          >
            Зберегти окремим квізом
          </button>
        )}
      </div>
    </Dialog>
  )
}
