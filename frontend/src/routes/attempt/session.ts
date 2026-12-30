import { HttpError } from '../../shared/api/httpClient'
import {
  command,
  readEpoch,
  rememberEpoch,
  tabId,
  type Answer,
  type Feedback,
  type Question,
  type View,
} from './attemptApi'
import { persist, readPending, reconcile, type Pending } from './answerQueue'

export type State = {
  view?: View
  status:
    'opening' | 'active' | 'offline' | 'locked' | 'unavailable' | 'finished'
  pending?: Pending
  busy: boolean
  localError?: boolean
  timedOut?: boolean
  notice?: string
  skipped?: { id: string; number: number }[]
  review?: { question: Question; feedback: Feedback }
}
export const initial: State = { status: 'opening', busy: false }
export function deadline(view: View, offline = false) {
  const times = [
    view.deadlineUtc,
    view.questionDeadlineUtc,
    offline ? view.disconnectAt : null,
  ]
  return Math.min(
    ...times.map((t) => (t ? Date.parse(t) - view.offset : Infinity)),
  )
}

type Action =
  | 'current'
  | 'heartbeat'
  | 'answers'
  | 'take-over'
  | 'finish'
  | `questions/${string}`

export function connectAttempt(id: string, notify: (state: State) => void) {
  const controller = new AbortController()
  const { signal } = controller
  const auth = { id, tabId: tabId(), epoch: readEpoch(id) }
  let state = initial
  let sending: Pending | undefined
  let loaded = false
  let saving = false
  let syncRequested = false
  let draftTimer: number | undefined
  let timer: number | undefined
  let reconnect: number | undefined
  let failures = 0
  let recovering = false
  const channel =
    typeof BroadcastChannel === 'undefined'
      ? null
      : new BroadcastChannel('quiboo-attempt-' + id)
  function update(patch: Partial<State>) {
    if (signal.aborted) return
    state = { ...state, ...patch }
    notify(state)
  }
  function save(value?: Pending) {
    void persist(id, auth.epoch, value).catch(() =>
      update({ localError: true }),
    )
  }
  function stopTimers() {
    window.clearTimeout(timer)
    window.clearTimeout(reconnect)
    window.clearTimeout(draftTimer)
    draftTimer = undefined
  }
  function locked(epoch: number) {
    stopTimers()
    syncRequested = false
    auth.epoch = epoch
    loaded = false
    update({
      ...initial,
      status: 'locked',
      view: undefined,
      pending: undefined,
      review: undefined,
      skipped: undefined,
      notice: undefined,
    })
  }
  if (channel)
    channel.onmessage = ({ data }) => {
      if (typeof data === 'number' && data > auth.epoch) locked(data)
    }
  function schedule() {
    window.clearTimeout(timer)
    if (!state.view || state.status !== 'active') return
    const remaining = deadline(state.view) - Date.now()
    timer = window.setTimeout(
      () => void run(remaining <= 60000 ? 'current' : 'heartbeat'),
      Math.max(40, Math.min(60000, remaining + 20)),
    )
  }
  function offline() {
    stopTimers()
    const remaining = state.view
      ? deadline(state.view, true) - Date.now()
      : Infinity
    update({
      status: 'offline',
      busy: false,
      notice: undefined,
      timedOut: remaining <= 0,
    })
    if (remaining > 0 && Number.isFinite(remaining))
      timer = window.setTimeout(() => update({ timedOut: true }), remaining)
    if (navigator.onLine !== false)
      reconnect = window.setTimeout(
        () => void run('current'),
        Math.min(30000, 1500 * 2 ** Math.min(failures++, 5)),
      )
  }
  function shouldSend() {
    return (
      state.pending &&
      (state.view?.question.type !== 'poll' || state.pending.confirm)
    )
  }
  function flush() {
    window.clearTimeout(draftTimer)
    if (shouldSend() && state.status === 'active') void run('answers')
  }

  async function accept(
    { result, review }: Awaited<ReturnType<typeof command>>,
    action: Action,
  ) {
    const old = state.view
    const pending = state.pending
    const feedback =
      review && old && review.questionId === old.question.id
        ? { question: old.question, feedback: review }
        : undefined
    if ('finishedAt' in result) {
      stopTimers()
      save()
      update({
        status: 'finished',
        view: undefined,
        skipped: undefined,
        review: feedback,
        pending: undefined,
        notice:
          pending && action !== 'answers'
            ? 'Час сплив. Зараховано лише прийняті сервером відповіді.'
            : undefined,
      })
      return
    }
    const offset = Date.parse(result.serverNow) - Date.now()
    if (!('question' in result)) {
      if (!old) throw Error('No active question')
      update({
        view: { ...old, ...result, offset },
        skipped: 'skipped' in result ? result.skipped : state.skipped,
      })
      return
    }
    const view = { ...result, offset }
    if (action === 'take-over') {
      if (view.epoch === auth.epoch) {
        // The server advanced an expired question first.
        loaded = false
        syncRequested = true
        return
      }
      auth.epoch = view.epoch
      rememberEpoch(id, view.epoch)
      channel?.postMessage(view.epoch)
    }
    let draft = pending
    if (!loaded) {
      try {
        draft = await readPending(id)
      } catch {
        update({ localError: true })
      }
      if (
        signal.aborted ||
        (state.status === 'locked' && action !== 'take-over')
      )
        return
      loaded = true
    }
    const next = draft && reconcile(draft, view.question, view.epoch)
    if (draft) save(next)
    const moved = old?.question.id !== view.question.id
    const unexpected =
      draft &&
      !next &&
      draft.requestId !== view.question.requestId &&
      action !== 'answers'
    const notice = unexpected
      ? 'Запитання або його час змінилися. Залишено відповідь сервера.'
      : moved && old && action === 'current'
        ? 'Час на попереднє запитання сплив.'
        : undefined
    update({
      status: 'active',
      timedOut: false,
      view,
      pending: next,
      skipped: moved ? undefined : state.skipped,
      notice,
      review: feedback ?? (moved ? undefined : state.review),
    })
  }

  async function run(action: Action, confirm = false) {
    if (
      signal.aborted ||
      state.status === 'finished' ||
      state.status === 'unavailable'
    )
      return
    if (state.status === 'locked' && action !== 'take-over') return
    if (saving) {
      if (action === 'current' || action === 'heartbeat') syncRequested = true
      return
    }
    if (action === 'answers' && !shouldSend()) return
    if (navigator.onLine === false && action !== 'take-over') {
      offline()
      return
    }
    window.clearTimeout(reconnect)
    saving = true
    const epoch = auth.epoch
    sending = action === 'answers' ? state.pending : undefined
    const body = sending
      ? {
          questionId: sending.questionId,
          requestId: sending.requestId,
          revision: sending.revision,
          confirm: sending.confirm,
          answer: sending.answer,
        }
      : action === 'finish'
        ? { confirm }
        : action === 'take-over' || action === 'heartbeat'
          ? {}
          : undefined
    const blocking =
      action === 'finish' ||
      action.startsWith('questions/') ||
      action === 'take-over' ||
      !!sending?.confirm
    if (blocking) update({ busy: true })
    try {
      const response = await command(
        auth,
        action,
        AbortSignal.any([signal, AbortSignal.timeout(15000)]),
        body,
      )
      if (signal.aborted || epoch !== auth.epoch) return
      await accept(response, action)
      if (action !== 'current' || !state.pending) recovering = false
      failures = 0
    } catch (error) {
      if (signal.aborted || epoch !== auth.epoch) return
      if (
        error instanceof HttpError &&
        error.status === 409 &&
        error.problem.epoch
      ) {
        locked(error.problem.epoch)
      } else if (
        error instanceof HttpError &&
        [401, 403, 404].includes(error.status)
      ) {
        stopTimers()
        update({
          status: 'unavailable',
          view: undefined,
          pending: undefined,
          notice:
            'Спроба недоступна для цього користувача або термін її зберігання сплив.',
        })
      } else if (
        error instanceof HttpError &&
        error.problem.title === 'Use the original browser.'
      ) {
        update({
          status: 'unavailable',
          view: undefined,
          notice: 'Продовжити тест можна лише в початковому браузері.',
        })
      } else if (
        error instanceof HttpError &&
        [400, 409, 413].includes(error.status) &&
        action !== 'current'
      ) {
        if (
          error.status !== 409 ||
          error.problem.title === 'Poll closed or vote already recorded.' ||
          recovering
        ) {
          save()
          update({
            pending: undefined,
            notice: 'Відповідь не прийнята. Перевір поточне запитання.',
          })
        } else {
          recovering = true
          syncRequested = true
        }
      } else if (action === 'take-over') {
        update({ notice: 'Не вдалося передати керування. Спробуй ще раз.' })
      } else offline()
    } finally {
      saving = false
      sending = undefined
      if (!signal.aborted) {
        if (state.busy) update({ busy: false })
        const refresh = syncRequested
        syncRequested = false
        if (
          state.status === 'locked' &&
          refresh &&
          action === 'take-over' &&
          epoch === auth.epoch
        )
          void run('take-over')
        else if (state.status === 'offline' && refresh && navigator.onLine)
          void run('current')
        else if (state.status === 'active' || state.status === 'opening') {
          schedule()
          if (refresh) void run('current')
          else if (shouldSend() && !draftTimer) flush()
        }
      }
    }
  }

  function edit(answer: Answer, confirm = false) {
    const view = state.view
    if (
      !view ||
      state.busy ||
      view.question.confirmed ||
      deadline(view, true) <= Date.now() ||
      state.pending?.confirm
    )
      return
    const pending: Pending = {
      epoch: auth.epoch,
      expires: Date.parse(view.disconnectAt) - view.offset,
      questionId: view.question.id,
      requestId: crypto.randomUUID(),
      revision: view.question.revision,
      previous: sending?.requestId ?? state.pending?.previous,
      answer,
      confirm,
    }
    update({ pending, notice: undefined, review: undefined })
    save(pending)
    window.clearTimeout(draftTimer)
    draftTimer = undefined
    if (
      state.status === 'offline' ||
      (view.question.type === 'poll' && !confirm)
    )
      return
    if (confirm || deadline(view) - Date.now() < 800) flush()
    else
      draftTimer = window.setTimeout(
        () => {
          draftTimer = undefined
          flush()
        },
        view.question.type === 'text' ? 350 : 120,
      )
  }
  function sync() {
    if (
      state.status === 'active' ||
      state.status === 'offline' ||
      state.status === 'opening'
    )
      void run('current')
  }
  window.addEventListener('online', sync, { signal })
  window.addEventListener(
    'offline',
    () => {
      if (state.status === 'active') offline()
    },
    { signal },
  )
  document.addEventListener(
    'visibilitychange',
    () => {
      if (document.visibilityState === 'visible') sync()
    },
    { signal },
  )
  window.addEventListener(
    'pageshow',
    (e) => {
      if (e.persisted) sync()
    },
    { signal },
  )
  void run('current')
  return {
    edit,
    sync,
    takeover: () => void run('take-over'),
    dismiss: () => update({ skipped: undefined }),
    navigate: (target: string) => {
      if (!saving && state.status === 'active' && !shouldSend()) {
        update({ skipped: undefined })
        void run(`questions/${target}`)
      }
    },
    finish: (confirm = false) => {
      if (!saving && state.status === 'active' && !shouldSend())
        void run('finish', confirm)
    },
    disconnect: () => {
      controller.abort()
      stopTimers()
      channel?.close()
    },
  }
}
