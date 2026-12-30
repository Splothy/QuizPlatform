import { useLocation } from 'react-router'
import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { sessionQuery } from '../../shared/api/accountApi'
import { post } from '../../shared/api/httpClient'
import { pageTitle } from '../../shared/brand'
import Dialog from '../../shared/components/Dialog'
import { useAccount } from '../account/useAccount'
import { useEndSession } from '../account/useEndSession'
import AccountProof from '../account/AccountProof'
import { PasswordReset } from './ForgotPage'
import { SetupFactor } from './FactorStep'
import { FactorFields, PasswordField, Submit } from './Fields'
import GoogleButton from './GoogleButton'
import { disableFactor } from './authApi'
import { fieldsOf } from './fieldsOf'
import { useTask } from './useTask'

const titles = {
  password: 'Зміна пароля',
  'email-change': 'Зміна пошти',
  unlink: 'Від’єднання Google',
  disable: 'Вимкнення 2FA',
  logout: 'Вихід з усіх пристроїв',
  delete: 'Видалення акаунта',
}
type Action = keyof typeof titles
function SecurityForm({ action }: { action: Action }) {
  const { user } = useAccount()
  const task = useTask()
  const end = useEndSession(user.id)
  if (action === 'password')
    return (
      <PasswordReset
        email={user.email}
        onDone={() => end('Пароль змінено. Увійди знову.')}
      />
    )
  if (action === 'email-change' || action === 'delete')
    return <AccountProof user={user} mode={action} />
  return (
    <form
      onSubmit={(e) => {
        const field = fieldsOf(e)
        void task.run(
          async () => {
            if (action === 'disable')
              await disableFactor({
                code: field('code').trim(),
                recovery: !!field('recovery'),
              })
            else if (action === 'unlink')
              await post('/auth/google/unlink', { password: field('password') })
            else await post('/auth/logout-all')
            await end(
              action === 'logout'
                ? 'Усі сеанси завершено.'
                : 'Зміни збережено. Увійди знову.',
            )
          },
          { 401: 'Перевір введені дані або повтори вхід.' },
        )
      }}
    >
      <fieldset disabled={task.pending}>
        <p>
          Завершаться всі сеанси, зокрема цей.
          {action === 'disable' && ' Резервні коди втратять чинність.'}
        </p>
        {action === 'disable' && <FactorFields />}
        {action === 'unlink' && <PasswordField label="Поточний пароль" />}
        <Submit
          {...task}
          label={
            action === 'logout'
              ? 'Завершити всі сеанси'
              : action === 'disable'
                ? 'Вимкнути й вийти'
                : 'Від’єднати й вийти'
          }
        />
      </fieldset>
    </form>
  )
}
export default function SecurityPage() {
  const { user } = useAccount()
  const { state } = useLocation()
  const [action, setAction] = useState<Action | 'enable' | undefined>(
    state?.changeEmail ? 'email-change' : undefined,
  )
  const client = useQueryClient()
  if (action === 'enable')
    return (
      <SetupFactor
        onDone={async () => {
          await client.fetchQuery(sessionQuery)
          setAction(undefined)
        }}
        onCancel={async () => setAction(undefined)}
      />
    )
  function button(type: Action | 'enable', label: string) {
    return (
      <button
        type="button"
        className={
          type === 'delete' ? 'danger button secondary' : 'button secondary'
        }
        onClick={() => setAction(type)}
      >
        {label}
      </button>
    )
  }
  return (
    <>
      <title>{pageTitle('Безпека акаунта')}</title>
      <h1>Безпека акаунта</h1>
      <div className="setting">
        <div>
          <strong>Електронна пошта</strong>
          <p>{user.email}</p>
        </div>
        {button('email-change', 'Змінити пошту')}
      </div>
      <div className="setting">
        <div>
          <strong>Пароль</strong>
          <p>
            {user.hasPassword
              ? 'Зміна через код із листа'
              : 'Вхід доступний тільки через Google'}
          </p>
        </div>
        {user.hasPassword ? (
          button('password', 'Змінити пароль')
        ) : (
          <GoogleButton mode="password" alternative={false} />
        )}
      </div>
      <div className="setting">
        <div>
          <strong>Google</strong>
          <p>
            {!user.googleLinked
              ? 'Не підключено'
              : user.hasPassword
                ? 'Підключено'
                : 'Щоб від’єднати Google, спершу створи пароль.'}
          </p>
        </div>
        {user.googleLinked ? (
          user.hasPassword && button('unlink', 'Від’єднати Google')
        ) : (
          <GoogleButton mode="link" alternative={false} />
        )}
      </div>
      <div className="setting">
        <div>
          <strong>Двофакторна автентифікація</strong>
          <p>
            {user.role !== 'User'
              ? 'Обов’язкова для адміністраторів'
              : user.twoFactorEnabled
                ? 'Authenticator увімкнено'
                : 'Додатковий захист через Authenticator'}
          </p>
        </div>
        {user.role === 'User' &&
          (user.twoFactorEnabled
            ? button('disable', 'Вимкнути 2FA')
            : button('enable', 'Налаштувати 2FA'))}
      </div>
      <div className="setting">
        <strong>Активні сеанси</strong>
        {button('logout', 'Вийти з усіх пристроїв')}
      </div>
      <div className="setting">
        <strong>Видалення акаунта</strong>
        {user.role === 'SuperAdmin' ? (
          <p>Власника платформи видалити не можна.</p>
        ) : (
          button('delete', 'Видалити акаунт')
        )}
      </div>
      {action && (
        <Dialog title={titles[action]} onDismiss={() => setAction(undefined)}>
          <div className="auth-body">
            <SecurityForm action={action} />
          </div>
        </Dialog>
      )}
    </>
  )
}
