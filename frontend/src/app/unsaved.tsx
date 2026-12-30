import { useRef, type ReactNode } from 'react'
import { useBlocker } from 'react-router'
import { UnsavedContext, confirmLeave } from './useUnsaved'
export function UnsavedProvider({ children }: { children: ReactNode }) {
  const guard = useRef(false)
  useBlocker(
    ({ currentLocation, nextLocation }) =>
      currentLocation.pathname !== nextLocation.pathname &&
      !confirmLeave(guard.current),
  )
  return (
    <UnsavedContext.Provider value={guard}>{children}</UnsavedContext.Provider>
  )
}
