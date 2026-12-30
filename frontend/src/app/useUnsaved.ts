import { createContext, useContext, useEffect } from 'react'
export const UnsavedContext = createContext({ current: false })
export function useUnsaved(dirty: boolean) {
  const dirtyRef = useContext(UnsavedContext)
  useEffect(() => {
    if (!dirty) return
    dirtyRef.current = true
    const warn = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => {
      dirtyRef.current = false
      window.removeEventListener('beforeunload', warn)
    }
  }, [dirtyRef, dirty])
}
export function confirmLeave(dirty: boolean) {
  return !dirty || window.confirm('Є незбережені зміни. Вийти й втратити їх?')
}
