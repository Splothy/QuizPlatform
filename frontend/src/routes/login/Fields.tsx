import { useState, type ComponentProps } from 'react'
import Icon from '../../shared/components/Icon'

export function EmailField() {
  return (
    <label className="auth-field">
      Електронна пошта
      <input
        id="email"
        type="email"
        required
        autoComplete="username"
        name="email"
        maxLength={254}
        placeholder="name@example.com"
      />
    </label>
  )
}
export function PasswordField({
  label = 'Пароль',
  name = 'password',
  fresh = false,
  error,
  ...input
}: {
  label?: string
  fresh?: boolean
  error?: string
} & ComponentProps<'input'>) {
  const [visible, setVisible] = useState(false)
  return (
    <div className="auth-field">
      <label htmlFor={name}>{label}</label>
      <div className="auth-password">
        <input
          id={name}
          type={visible ? 'text' : 'password'}
          name={name}
          required
          minLength={fresh ? 12 : 1}
          maxLength={128}
          autoComplete={fresh ? 'new-password' : 'current-password'}
          aria-invalid={!!error}
          aria-describedby={error ? name + '-error' : undefined}
          {...input}
        />
        <button
          type="button"
          className="icon-button"
          aria-label={
            (visible ? 'Приховати ' : 'Показати ') + label.toLowerCase()
          }
          aria-pressed={visible}
          onClick={() => setVisible(!visible)}
        >
          <Icon name={visible ? 'eyeOff' : 'eye'} />
        </button>
      </div>
      {error && (
        <small role="alert" id={name + '-error'}>
          {error}
        </small>
      )}
    </div>
  )
}
export function CodeField({
  name = 'code',
  label = 'Код із листа',
  recovery = false,
  optional = false,
}: {
  label?: string
  recovery?: boolean
  optional?: boolean
  name?: string
}) {
  return (
    <label className="auth-field">
      {label}
      <input
        key={String(recovery)}
        name={name}
        className={recovery ? '' : 'digits'}
        type="text"
        required={!optional}
        minLength={6}
        maxLength={recovery ? 64 : 6}
        inputMode={recovery ? 'text' : 'numeric'}
        pattern={recovery ? undefined : '[0-9]{6}'}
        autoComplete="one-time-code"
        placeholder={recovery ? 'Резервний код' : '000000'}
      />
    </label>
  )
}
export function FactorFields({ optional = false }: { optional?: boolean }) {
  const [recovery, setRecovery] = useState(false)
  return (
    <>
      <CodeField
        recovery={recovery}
        optional={optional}
        label={
          (recovery ? 'Одноразовий резервний код' : 'Код Authenticator') +
          (optional ? ' (якщо ввімкнено 2FA)' : '')
        }
      />
      <label className="factor-switch">
        <input
          type="checkbox"
          name="recovery"
          checked={recovery}
          onChange={(e) => setRecovery(e.target.checked)}
        />
        Використати резервний код
      </label>
    </>
  )
}

export function Submit({
  pending,
  error,
  label,
}: {
  pending: boolean
  error: string
  label: string
}) {
  return (
    <>
      {error && <p role="alert">{error}</p>}
      <button
        type="submit"
        className="button primary"
        disabled={pending}
        aria-busy={pending}
      >
        {pending ? 'Зачекай…' : label}
      </button>
    </>
  )
}
