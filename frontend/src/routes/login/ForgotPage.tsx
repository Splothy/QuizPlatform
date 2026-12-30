import { fieldsOf } from './fieldsOf'
import { useState } from 'react'
import { Link } from 'react-router'
import { forgotPassword, resetPassword } from './authApi'
import AuthFrame from './AuthFrame'
import { CodeField, EmailField, PasswordField, Submit } from './Fields'
import ResendButton from './ResendButton'
import { useTask } from './useTask'

export default function ForgotPage() {
  return <PasswordReset />
}
export function PasswordReset({
  email,
  onDone,
}: {
  email?: string
  onDone?: () => Promise<void>
}) {
  const [challenge, setChallenge] = useState<{ email: string; id: string }>()
  const [done, setDone] = useState(false)
  const [mismatch, setMismatch] = useState(false)
  const task = useTask()
  function send(email: string) {
    void task.run(async () => {
      const id = await forgotPassword(email)
      setMismatch(false)
      setChallenge({ email, id })
    })
  }
  const body = (
    <>
      {done ? (
        <p>
          Увійди з новим паролем. Якщо було ввімкнено 2FA, тобі також
          знадобиться другий фактор.
        </p>
      ) : challenge ? (
        <>
          <p>
            Якщо для цієї пошти є акаунт із паролем, на неї надійде код. Він діє
            10 хвилин.
          </p>
          <form
            key={challenge.id}
            onSubmit={(event) => {
              const field = fieldsOf(event)
              const password = field('password')
              setMismatch(password !== field('confirm'))
              if (password !== field('confirm')) return
              void task.run(
                async () => {
                  await resetPassword(challenge.id, field('code'), password)
                  if (onDone) await onDone()
                  else setDone(true)
                },
                { 400: 'Код неправильний або його строк дії минув.' },
              )
            }}
          >
            <fieldset disabled={task.pending}>
              <CodeField />
              <PasswordField
                fresh
                label="Новий пароль"
                placeholder="Від 12 символів"
              />
              <PasswordField
                fresh
                name="confirm"
                label="Повтори пароль"
                error={mismatch ? 'Паролі не збігаються' : undefined}
              />
              <Submit {...task} label="Змінити пароль" />
              <ResendButton onClick={() => send(challenge.email)} />
              {!email && (
                <button
                  type="button"
                  className="auth-text"
                  onClick={() => setChallenge(undefined)}
                >
                  Змінити пошту
                </button>
              )}
            </fieldset>
          </form>
        </>
      ) : email ? (
        <>
          <p>
            Надішлемо код на {email}. Після зміни пароля потрібно буде знову
            увійти на всіх пристроях.
          </p>
          <button
            className="button primary"
            type="button"
            disabled={task.pending}
            onClick={() => send(email)}
          >
            Надіслати код
          </button>
          {task.error && <p role="alert">{task.error}</p>}
        </>
      ) : (
        <>
          <p>Введи пошту свого акаунта, щоб отримати код для зміни пароля.</p>
          <form onSubmit={(event) => send(fieldsOf(event)('email').trim())}>
            <fieldset disabled={task.pending}>
              <EmailField />
              <Submit {...task} label="Надіслати код" />
            </fieldset>
          </form>
        </>
      )}
    </>
  )
  if (email) return body
  return (
    <AuthFrame
      title={
        done
          ? 'Пароль змінено'
          : challenge
            ? 'Зміна пароля'
            : 'Відновлення пароля'
      }
    >
      {body}
      <Link className="auth-text" to="/login">
        Повернутись до входу
      </Link>
    </AuthFrame>
  )
}
