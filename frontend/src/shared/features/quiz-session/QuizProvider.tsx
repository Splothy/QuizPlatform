import { useState, type ReactNode } from 'react'
import { createStore } from 'zustand'
import { QuizContext, type QuizStore } from './quizContext'
import { quizReducer } from './quizReducer'

export default function QuizProvider({ children }: { children: ReactNode }) {
  const [store] = useState(() =>
    createStore<QuizStore>((set) => ({
      session: null,
      dispatch: (action) =>
        set((state) => {
          const session = quizReducer(state.session, action)
          return session === state.session ? state : { session }
        }),
    })),
  )

  return <QuizContext value={store}>{children}</QuizContext>
}
