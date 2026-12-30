import { database } from '../../shared/utils/localDrafts'
import { z } from 'zod'
import { quizSchema, type QuizDocument } from './quizSchema'

const backup = z.object({
  writer: z.string(),
  updated: z.number(),
  revision: z.int(),
  document: quizSchema,
})
export type Backup = z.infer<typeof backup>
// Вкладки не видаляють незбережені зміни одна одної.
export async function recover(owner: string, id: string) {
  const db = await database()
  return new Promise<Backup | undefined>((resolve, reject) => {
    const range = IDBKeyRange.bound([owner, id], [owner, id, []])
    const read = db.transaction('drafts').objectStore('drafts').getAll(range)
    read.onsuccess = () =>
      resolve(
        read.result
          .flatMap((row) => {
            const value = backup.safeParse(row)
            return value.success ? [value.data] : []
          })
          .sort((a, b) => b.updated - a.updated)[0],
      )
    read.onerror = () => reject(read.error)
  })
}
export async function persist(
  owner: string,
  id: string,
  writer: string,
  revision: number,
  document?: QuizDocument,
  previous?: Backup,
) {
  const db = await database()
  return new Promise<void>((resolve, reject) => {
    const tx = db.transaction('drafts', 'readwrite')
    tx.oncomplete = () => resolve()
    tx.onabort = () => reject(tx.error)
    const store = tx.objectStore('drafts')
    const key = [owner, id, writer]
    if (document)
      store.put({ writer, updated: Date.now(), revision, document }, key)
    else store.delete(key)
    if (id) store.delete([owner, '', writer])
    if (previous) {
      const old = [owner, id, previous.writer]
      const check = store.get(old)
      check.onsuccess = () => {
        if (check.result?.updated === previous.updated) store.delete(old)
      }
    }
  })
}
