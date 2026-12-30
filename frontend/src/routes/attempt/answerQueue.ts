import { z } from 'zod'
import { answerSchema, type Question } from './attemptApi'

// There can only be one unanswered write per attempt. Navigation waits for its acknowledgement.
const record = z.object({
  epoch: z.int(),
  expires: z.number(),
  questionId: z.guid(),
  requestId: z.guid(),
  revision: z.int(),
  previous: z.guid().optional(),
  answer: answerSchema,
  confirm: z.boolean(),
})
export type Pending = z.infer<typeof record>
let db: Promise<IDBDatabase> | undefined
function open() {
  db ??= new Promise<IDBDatabase>((resolve, reject) => {
    const connection = indexedDB.open('quiboo-play', 1)
    connection.onupgradeneeded = () =>
      connection.result
        .createObjectStore('pending')
        .createIndex('expires', 'expires')
    connection.onerror = () => reject(connection.error)
    connection.onsuccess = () => {
      const storage = connection.result
      storage.onversionchange = () => {
        storage.close()
        db = undefined
      }
      const expired = storage
        .transaction('pending', 'readwrite')
        .objectStore('pending')
        .index('expires')
        .openCursor(IDBKeyRange.upperBound(Date.now()))
      expired.onsuccess = () => {
        const cursor = expired.result
        if (cursor) {
          cursor.delete()
          cursor.continue()
        }
      }
      resolve(storage)
    }
  })
  return db
}
export async function readPending(id: string) {
  const storage = await open()
  return new Promise<Pending | undefined>((resolve, reject) => {
    const query = storage.transaction('pending').objectStore('pending').get(id)
    query.onsuccess = () => resolve(record.safeParse(query.result).data)
    query.onerror = () => reject(query.error)
  })
}
export async function persist(id: string, epoch: number, value?: Pending) {
  const storage = await open()
  return new Promise<void>((resolve, reject) => {
    const tx = storage.transaction('pending', 'readwrite')
    tx.oncomplete = () => resolve()
    tx.onabort = () => reject(tx.error)
    const store = tx.objectStore('pending')
    const current = store.get(id)
    current.onsuccess = () => {
      if (current.result?.epoch > epoch) return
      if (value) store.put(value, id)
      else store.delete(id)
    }
  })
}

// If an edit follows an in-flight save, only that exact acknowledgement can advance its revision.
export function reconcile(
  pending: Pending,
  question: Question,
  epoch: number,
): Pending | undefined {
  if (
    question.id !== pending.questionId ||
    question.confirmed ||
    question.requestId === pending.requestId ||
    pending.epoch > epoch
  )
    return
  if (question.revision === pending.revision) return { ...pending, epoch }
  if (
    pending.previous &&
    pending.previous === question.requestId &&
    question.revision === pending.revision + 1
  )
    return {
      ...pending,
      epoch,
      revision: question.revision,
      previous: undefined,
    }
}
