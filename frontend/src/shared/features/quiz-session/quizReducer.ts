export type QuizSession = {
  quizId: string
  order: string[]
  index: number
  answers: Partial<Record<string, string | null>>
  deadline: number | null
  finished: boolean
}

export type QuizAction =
  | {
      type: 'started'
      quizId: string
      order: string[]
      deadline: number | null
    }
  | {
      type: 'answered'
      questionId: string
      answerId: string
      at: number
    }
  | { type: 'skipped'; questionId: string }
  | { type: 'next'; questionId: string; deadline: number | null }
  | { type: 'reset' }

export function quizReducer(
  state: QuizSession | null,
  action: QuizAction,
): QuizSession | null {
  if (action.type === 'reset') return null
  if (action.type === 'started') {
    return {
      quizId: action.quizId,
      order: action.order,
      index: 0,
      answers: {},
      deadline: action.deadline,
      finished: false,
    }
  }

  if (
    !state ||
    state.finished ||
    state.order[state.index] !== action.questionId
  )
    return state
  const answered = Object.hasOwn(state.answers, action.questionId)

  if (action.type === 'answered' || action.type === 'skipped') {
    if (answered) return state
    const answerId =
      action.type === 'skipped' ||
      (state.deadline !== null && action.at >= state.deadline)
        ? null
        : action.answerId
    return {
      ...state,
      answers: {
        ...state.answers,
        [action.questionId]: answerId,
      },
    }
  }

  if (!answered) return state
  if (state.index === state.order.length - 1)
    return { ...state, finished: true }
  return { ...state, index: state.index + 1, deadline: action.deadline }
}
