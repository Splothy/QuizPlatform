import { useRef, useState } from 'react'
import { HttpError } from '../../shared/api/httpClient'

function describe(error: unknown, messages: Partial<Record<number, string>>) {
  if (error instanceof HttpError) {
    return messages[error.status] ?? error.message
  }
  return 'Не вдалося виконати запит. Перевір з’єднання й спробуй ще раз.'
}

// Паролі та одноразові коди не потрапляють до кешу мутацій.
export function useTask() {
  const busy = useRef(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  async function run(
    task: () => Promise<void>,
    messages: Partial<Record<number, string>> = {},
  ) {
    if (busy.current) return
    busy.current = true
    setPending(true)
    setError('')
    try {
      await task()
    } catch (e) {
      setError(describe(e, messages))
    } finally {
      busy.current = false
      setPending(false)
    }
  }
  return { pending, error, run }
}
