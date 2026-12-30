import { fieldsOf } from './fieldsOf'
import { brand } from '../../shared/brand'
import { Link, useLocation, useSearchParams } from 'react-router'
import { login } from '../../shared/api/accountApi'
import AuthFrame from './AuthFrame'
import { EmailField, PasswordField, Submit } from './Fields'
import GoogleButton from './GoogleButton'
import FactorStep from './FactorStep'
import { useTask } from './useTask'
import { useSignIn } from './useSignIn'

export default function LoginPage() {
  const { state } = useLocation()
  const [params] = useSearchParams()
  const flow = useSignIn()
  const task = useTask()
  if (flow.step) return <FactorStep flow={flow} />
  return (
    <AuthFrame title="Вхід">
      {typeof state?.message === 'string' && (
        <p role="status">{state.message}</p>
      )}
      <p>
        Уперше в {brand}?{' '}
        <Link to={'/register' + (params.size ? '?' + params : '')}>
          Зареєструватися
        </Link>
      </p>
      <form
        onSubmit={(event) => {
          const field = fieldsOf(event)
          void task.run(
            async () =>
              flow.finish(
                await login(field('email').trim(), field('password')),
              ),
            {
              401: 'Перевір пошту й пароль. Якщо доступ заблоковано, увійти не вдасться.',
              403: 'Вхід до акаунта недоступний.',
            },
          )
        }}
      >
        <fieldset disabled={task.pending}>
          <EmailField />
          <PasswordField />
          <Link className="forgot-link" to="/forgot-password">
            Забув пароль?
          </Link>
          <Submit {...task} label="Увійти" />
        </fieldset>
      </form>
      <GoogleButton mode="login" />
      <Link to="/invitation">Маю запрошення</Link>
      <p className="auth-note">
        Видалив акаунт? <Link to="/restore">Відновити</Link>
      </p>
    </AuthFrame>
  )
}
