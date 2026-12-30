import { useState, type FormEvent } from 'react'
import { useLoginDestination } from './useLoginDestination'
import { getCsrfToken } from '../../shared/api/httpClient'
import type { GoogleMode } from './authApi'

const labels = {
  link: 'Прив’язати Google',
  password: 'Створити пароль через Google',
  'email-change': 'Підтвердити через Google',
  delete: 'Підтвердити через Google',
  login: 'Увійти через Google',
  register: 'Реєстрація через Google',
  restore: 'Відновити через Google',
}

export default function GoogleButton({
  mode,
  alternative = true,
}: {
  mode: GoogleMode
  alternative?: boolean
}) {
  const destination = useLoginDestination()
  const [error, setError] = useState(false)
  const [pending, setPending] = useState(false)

  async function start(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending) return
    const form = event.currentTarget
    setPending(true)
    setError(false)
    try {
      const token = await getCsrfToken()
      if (!form.isConnected) return
      const input = form.querySelector('input')
      if (!input) return
      input.value = token
      try {
        sessionStorage.setItem('google.return', destination)
      } catch {
        /* Повернемося на головну. */
      }
      form.submit()
    } catch {
      setError(true)
      setPending(false)
    }
  }
  return (
    <>
      {alternative && <div className="auth-divider">або</div>}
      <form
        method="post"
        action={'/api/auth/google/start/' + mode + '?web=true'}
        onSubmit={start}
      >
        <input type="hidden" name="__RequestVerificationToken" />
        <button className="button secondary google-button" disabled={pending}>
          <svg width="20" height="20" aria-hidden="true" viewBox="0 0 24 24">
            <path
              fill="#4285f4"
              d="M22.6 12.3c0-.8-.1-1.5-.2-2.2H12v4.3h6a5.3 5.3 0 0 1-2.3 3.5v2.8h3.6c2.1-2 3.3-4.9 3.3-8.4Z"
            />
            <path
              fill="#34a853"
              d="M12 23c3 0 5.5-1 7.3-2.4l-3.6-2.8a6.6 6.6 0 0 1-10-3.5H2v2.9A11 11 0 0 0 12 23Z"
            />
            <path
              fill="#fbbc05"
              d="M5.7 14.3a7 7 0 0 1 0-4.6V6.8H2a11 11 0 0 0 0 10.4Z"
            />
            <path
              fill="#ea4335"
              d="M12 5.3c1.7 0 3.2.6 4.4 1.7l3.2-3.1A11 11 0 0 0 2 6.8l3.7 2.9A6.6 6.6 0 0 1 12 5.3Z"
            />
          </svg>
          {labels[mode]}
        </button>
        {error && (
          <p role="alert">Не вдалося розпочати вхід. Спробуй ще раз.</p>
        )}
      </form>
    </>
  )
}
