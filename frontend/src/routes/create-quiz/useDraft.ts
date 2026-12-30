import { useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { sessionQuery } from '../../shared/api/accountApi'
import { HttpError, get, post, request } from '../../shared/api/httpClient'
import { useUnsaved } from '../../app/useUnsaved'
import { libraryError, quizPath } from '../library/libraryApi'
import {
  draftSchema,
  startQuiz,
  type Draft,
  type QuizDocument,
} from './quizSchema'
import { persist, recover, type Backup } from './draftStorage'

async function fetchDraft(id: string, signal?: AbortSignal) {
  return draftSchema.parse(
    await get(quizPath(encodeURIComponent(id)) + '/draft', signal),
  )
}
function sameContent(a: QuizDocument, b: QuizDocument) {
  const normalized = (doc: QuizDocument) =>
    JSON.stringify({
      ...doc,
      title: doc.title.trim(),
      description: doc.description.trim(),
      categoryIds: [...doc.categoryIds].sort(),
    })
  return normalized(a) === normalized(b)
}
export function editorQuery(owner: string, id: string) {
  return {
    queryKey: ['quizzes', 'mine', owner, 'editor', id],
    queryFn: async ({ signal }: { signal: AbortSignal }) => {
      const [server, local] = await Promise.all([
        id ? fetchDraft(id, signal) : undefined,
        recover(owner, id).catch(() => null),
      ])
      if (server && local && sameContent(local.document, server.document)) {
        await persist(owner, id, '', server.revision, undefined, local).catch(
          () => {},
        )
        return { server, local: undefined }
      }
      return { server, local }
    },
    staleTime: Infinity,
    gcTime: 0,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  }
}
export type Initial = {
  server: Draft | undefined
  local: Backup | null | undefined
}
type Conflict = { server?: Draft; backup?: Backup }

export function useDraft(owner: string, { server, local }: Initial) {
  const client = useQueryClient()
  const resume =
    local && server && local.revision === server.revision ? local : undefined
  const [writer] = useState(() => crypto.randomUUID())
  const [document, setDocument] = useState(
    () => resume?.document ?? server?.document ?? startQuiz(),
  )
  const [saved, setSaved] = useState(server)
  const [offline, setOffline] = useState(!navigator.onLine)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [conflict, setConflict] = useState<Conflict | undefined>(() =>
    local && !resume ? { server, backup: local } : undefined,
  )
  const [storageError, setStorageError] = useState(local === null)
  const [localSaved, setLocalSaved] = useState(false)
  const [dirty, setDirty] = useState(!!resume)
  const state = useRef({
    base: server,
    latest: document,
    dirty: !!resume,
    blocked: !!conflict,
    recheck: !!resume || !navigator.onLine,
    forgotten: false,
    uncertain: false,
    alive: true,
  })
  const pending = useRef<Promise<Draft | undefined> | null>(null)
  const delay = useRef<number | undefined>(undefined)
  const cacheDelay = useRef<number | undefined>(undefined)
  useUnsaved(dirty || !!conflict)

  function storeLocal(previous?: Backup) {
    if (state.current.forgotten) return
    window.clearTimeout(cacheDelay.current)
    const { base, latest, dirty } = state.current
    void persist(
      owner,
      base?.id ?? '',
      writer,
      base?.revision ?? 0,
      dirty ? latest : undefined,
      previous,
    ).then(
      () => {
        if (latest === state.current.latest) setLocalSaved(dirty)
      },
      () => setStorageError(true),
    )
  }
  function change(next: QuizDocument) {
    state.current.latest = next
    state.current.dirty = true
    setDocument(next)
    setDirty(true)
    setLocalSaved(false)
    if (!state.current.uncertain) setError('')
    window.clearTimeout(cacheDelay.current)
    cacheDelay.current = window.setTimeout(() => storeLocal(), 180)
    window.clearTimeout(delay.current)
    delay.current = window.setTimeout(() => void save(), 3000)
  }
  function accept(result: Draft) {
    state.current.base = result
    setSaved(result)
    void client.invalidateQueries({ queryKey: ['drafts', result.id] })
    void client.invalidateQueries({
      queryKey: ['quizzes', 'mine', owner, 'list'],
      refetchType: 'none',
    })
  }
  async function conflictWithServer() {
    const current = state.current
    if (!current.base) return
    current.blocked = true
    try {
      const latest = await fetchDraft(current.base.id)
      setConflict({ server: latest })
    } catch {
      current.blocked = false
      setError('Не вдалося отримати нову версію. Повтори збереження.')
    }
  }
  async function verifyOwner() {
    const session = await client.fetchQuery({
      ...sessionQuery,
      networkMode: 'always',
    })
    if (session?.id !== owner || !state.current.alive) throw new HttpError(401)
  }
  async function choose(choice: 'local' | 'server' | 'copy') {
    if (!conflict || saving) return
    const { server, backup } = conflict
    const current = state.current
    setError('')
    if (choice === 'local') {
      current.blocked = false
      current.base = server
      current.recheck = true
      setSaved(server)
      setConflict(undefined)
      change(backup?.document ?? current.latest)
      storeLocal(backup)
      await save(true)
      return
    }
    setSaving(true)
    try {
      let next: Draft | undefined
      if (server) {
        await verifyOwner()
        next =
          choice === 'copy'
            ? draftSchema.parse(
                await post('/quizzes', backup?.document ?? current.latest),
              )
            : await fetchDraft(server.id)
      }
      if (!current.alive) return
      current.dirty = false
      current.blocked = false
      storeLocal(backup)
      current.latest = next?.document ?? startQuiz()
      current.base = next
      if (next) accept(next)
      setDocument(current.latest)
      setConflict(undefined)
      setDirty(false)
    } catch (e) {
      setError(libraryError(e instanceof Error ? e : new Error()))
    } finally {
      setSaving(false)
    }
  }

  // Єдиний запис у польоті. Проміжні зміни замінюються останнім станом документа.
  async function drain() {
    const current = state.current
    setSaving(true)
    setError('')
    let creating = false
    try {
      if (!current.base || current.recheck) {
        await verifyOwner()
        if (current.base) {
          const remote = await fetchDraft(current.base.id)
          if (sameContent(current.latest, remote.document)) {
            accept(remote)
            current.dirty = false
            setDirty(false)
            storeLocal()
          } else if (remote.revision !== current.base.revision) {
            current.blocked = true
            setConflict({ server: remote })
            return
          }
        }
        current.recheck = false
      }
      while (
        current.alive &&
        current.dirty &&
        !current.blocked &&
        navigator.onLine
      ) {
        const { base, latest } = current
        creating = !base
        const response = base
          ? await request(quizPath(base.id) + '/draft', {
              method: 'PUT',
              data: { revision: base.revision, document: latest },
            })
          : await post('/quizzes', latest)
        const result = draftSchema.parse(response)
        accept(result)
        current.dirty = latest !== current.latest
        setDirty(current.dirty)
        storeLocal()
      }
      return current.dirty ? undefined : current.base
    } catch (e) {
      storeLocal()
      if (
        e instanceof HttpError &&
        e.status === 409 &&
        current.base &&
        e.problem.title === 'Draft changed. Reload before saving.'
      )
        await conflictWithServer()
      else {
        current.uncertain =
          creating && (!(e instanceof HttpError) || e.status >= 500)
        setError(
          current.uncertain
            ? 'Сервер не підтвердив створення. Перевір «Мої квізи» перед повторним збереженням.'
            : libraryError(e instanceof Error ? e : new Error()),
        )
      }
    } finally {
      setSaving(false)
    }
  }
  function save(manual = false): Promise<Draft | undefined> {
    window.clearTimeout(delay.current)
    const current = state.current
    if (pending.current) return pending.current
    if (current.blocked || !current.alive) return Promise.resolve(undefined)
    if (!current.dirty && current.base) return Promise.resolve(current.base)
    if (!current.dirty && !manual) return Promise.resolve(undefined)
    if (current.uncertain) {
      if (
        !manual ||
        !window.confirm(
          'Створення могло завершитися. Повторити з ризиком створення копії?',
        )
      )
        return Promise.resolve(undefined)
      current.uncertain = false
    }
    const firstWrite = !current.dirty
    current.dirty = true
    setDirty(true)
    if (firstWrite && navigator.onLine) storeLocal()
    if (!navigator.onLine) {
      storeLocal()
      return Promise.resolve(undefined)
    }
    pending.current = drain().finally(() => {
      pending.current = null
    })
    return pending.current
  }
  const reconnect = useRef(save)
  useEffect(() => {
    reconnect.current = save
  })
  useEffect(() => {
    const current = state.current
    current.alive = true
    function online() {
      setOffline(false)
      void reconnect.current()
    }
    function offline() {
      current.recheck = true
      setOffline(true)
    }
    function signOut(e: Event) {
      if (e instanceof CustomEvent && e.detail === owner) {
        current.forgotten = true
        current.alive = false
        current.dirty = false
        window.clearTimeout(delay.current)
        window.clearTimeout(cacheDelay.current)
      }
    }
    function flush() {
      if (current.dirty)
        void persist(
          owner,
          current.base?.id ?? '',
          writer,
          current.base?.revision ?? 0,
          current.latest,
        ).catch(() => {})
    }
    window.addEventListener('quiboo-signout', signOut)
    window.addEventListener('online', online)
    window.addEventListener('offline', offline)
    window.addEventListener('pagehide', flush)
    return () => {
      current.alive = false
      window.clearTimeout(delay.current)
      window.clearTimeout(cacheDelay.current)
      window.removeEventListener('quiboo-signout', signOut)
      window.removeEventListener('online', online)
      window.removeEventListener('offline', offline)
      window.removeEventListener('pagehide', flush)
      flush()
    }
  }, [owner, writer])
  useEffect(() => {
    if (!resume) return
    const timer = window.setTimeout(() => {
      if (!state.current.dirty) return
      void persist(
        owner,
        server?.id ?? '',
        writer,
        resume.revision,
        state.current.latest,
        resume,
      ).catch(() => setStorageError(true))
      void reconnect.current()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [owner, resume, writer, server?.id])
  const status = saving
    ? 'Збереження…'
    : conflict
      ? 'Вибери версію'
      : offline
        ? dirty && localSaved
          ? 'Офлайн · збережено на пристрої'
          : 'Немає мережі'
        : error
          ? 'Помилка збереження'
          : dirty
            ? 'Є зміни'
            : saved
              ? 'Збережено'
              : 'Нова чернетка'
  return {
    document,
    saved,
    change,
    save,
    accept,
    conflict,
    conflictWithServer,
    choose,
    offline,
    saving,
    error,
    storageError,
    dirty,
    status,
  }
}
