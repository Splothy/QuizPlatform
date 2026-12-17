import { createContext, use } from 'react'
import { useStore, type StoreApi } from 'zustand'
import { useShallow } from 'zustand/react/shallow'
import type { QuizAction, QuizSession } from './quizReducer'

export type QuizStore = {
  session: QuizSession | null
  dispatch: (action: QuizAction) => void
}

export const QuizContext = createContext<StoreApi<QuizStore> | null>(null)

function useQuizStore() {
  const store = use(QuizContext)
  if (!store) throw new Error('QuizProvider is missing')
  return store
}

export function useQuizSession<T>(select: (session: QuizSession | null) => T) {
  const store = useQuizStore()
  return useStore(
    store,
    useShallow((state) => select(state.session)),
  )
}

export function useQuizDispatch() {
  return useStore(useQuizStore(), (state) => state.dispatch)
}
