let connection: Promise<IDBDatabase> | undefined
export function database() {
  if (!connection) {
    connection = new Promise<IDBDatabase>((resolve, reject) => {
      const open = indexedDB.open('quiboo-editor', 1)
      open.onupgradeneeded = () => open.result.createObjectStore('drafts')
      open.onerror = () => reject(open.error)
      open.onsuccess = () => resolve(open.result)
    })
  }
  return connection
}

function authorRange(owner: string) {
  return IDBKeyRange.bound([owner], [owner, []])
}
export async function hasDrafts(owner: string) {
  const db = await database()
  return new Promise<boolean>((resolve, reject) => {
    const query = db
      .transaction('drafts')
      .objectStore('drafts')
      .count(authorRange(owner))
    query.onsuccess = () => resolve(query.result > 0)
    query.onerror = () => reject(query.error)
  })
}
export async function forgetDrafts(owner: string) {
  window.dispatchEvent(new CustomEvent('quiboo-signout', { detail: owner }))
  const db = await database()
  return new Promise<void>((resolve, reject) => {
    const tx = db.transaction('drafts', 'readwrite')
    tx.oncomplete = () => resolve()
    tx.onabort = () => reject(tx.error)
    tx.objectStore('drafts').delete(authorRange(owner))
  })
}
