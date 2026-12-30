import { HttpError, request } from '../../shared/api/httpClient'
import { type Answer } from '../attempt/attemptApi'
import { ack, path, type Room } from './liveApi'

export type Draft = {
  value: Answer
  status: 'editing' | 'sending' | 'saved' | 'confirmed' | 'error' | 'retry'
  locked: boolean
}
type Write = {
  answer: Answer
  confirm: boolean
  requestId: string
  questionId: string
  revision: number
}
export function initialDraft(room: Room): Draft {
  return {
    value: room.saved?.answer ?? {},
    status: room.saved?.confirmed
      ? 'confirmed'
      : room.saved?.answer
        ? 'saved'
        : 'editing',
    locked: !!room.saved?.confirmed,
  }
}
// One in-flight revision. Keystrokes update the next draft without replacing the active request ID.
export function answerWriter(
  initial: Room,
  publish: (draft: Draft) => void,
  sync: () => void,
) {
  const controller = new AbortController()
  const { signal } = controller
  let room = initial
  let draft = initialDraft(room)
  let revision = room.saved?.revision ?? 0
  let sending = false,
    online = false,
    dirty = false
  let pending: Write | undefined
  let timer: number | undefined
  let retries = 0
  function update(next: Draft) {
    draft = next
    publish(draft)
  }
  function commit(write: Write) {
    pending = undefined
    revision = write.revision + 1
    retries = 0
    if (!dirty)
      update({
        ...draft,
        status: write.confirm
          ? 'confirmed'
          : Object.keys(write.answer).length
            ? 'saved'
            : 'editing',
        locked: write.confirm,
      })
  }
  async function flush() {
    window.clearTimeout(timer)
    if (
      !online ||
      sending ||
      signal.aborted ||
      !room.question ||
      (!dirty && !pending) ||
      room.pausedAt
    )
      return
    if (room.deadline && Date.now() + room.offset >= Date.parse(room.deadline))
      return
    if (!pending) {
      pending = {
        questionId: room.question.id,
        requestId: crypto.randomUUID(),
        revision,
        answer: draft.value,
        confirm: draft.locked,
      }
      dirty = false
    }
    const input = pending
    sending = true
    try {
      const result = ack.parse(
        await request(path(room.runId) + '/answers', {
          method: 'POST',
          data: { round: room.revision, input },
          signal: AbortSignal.any([signal, AbortSignal.timeout(10000)]),
        }),
      )
      if (signal.aborted) return
      commit(input)
      if (result.revision > room.revision) timer = window.setTimeout(sync, 900)
      else if (dirty) timer = window.setTimeout(flush, 0)
    } catch (error) {
      if (signal.aborted) return
      if (
        error instanceof HttpError &&
        error.status < 500 &&
        error.status !== 429
      ) {
        pending = undefined
        dirty = false
        update({ ...draft, status: 'error', locked: false })
        sync()
      } else {
        online = false
        update({ ...draft, status: 'retry' })
        const delay =
          error instanceof HttpError ? Number(error.retryAfter) * 1000 : 0
        timer = window.setTimeout(
          sync,
          delay || Math.min(5000, 400 * 2 ** Math.min(retries++, 4)),
        )
      }
    } finally {
      sending = false
    }
  }
  return {
    edit(value: Answer, confirm = false) {
      if (draft.locked || !online || signal.aborted) return
      const vote = room.question?.type === 'poll' && !confirm
      update({ value, locked: confirm, status: vote ? 'editing' : 'sending' })
      if (vote) return
      dirty = true
      window.clearTimeout(timer)
      if (confirm) void flush()
      else
        timer = window.setTimeout(
          flush,
          room.question?.type === 'text' ? 220 : 80,
        )
    },
    observe(next: Room, connected: boolean) {
      if (
        next.revision !== room.revision ||
        next.question?.id !== room.question?.id
      )
        return
      room = next
      online = connected && !next.pausedAt
      if (!online || sending) return
      window.clearTimeout(timer)
      const saved = next.saved
      if (saved && saved.revision > revision) {
        if (pending?.requestId === saved.requestId) commit(pending)
        else {
          revision = saved.revision
          dirty = false
          pending = undefined
          update(initialDraft(next))
        }
      }
      if (pending || dirty) void flush()
    },
    dispose() {
      controller.abort()
      window.clearTimeout(timer)
    },
  }
}
