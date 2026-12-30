import { fieldsOf } from './fieldsOf'
import { brand } from '../../shared/brand'
import { useState } from 'react'
import { Link } from 'react-router'
import AuthFrame from './AuthFrame'
import { restoreAccount } from './authApi'
import { EmailField, PasswordField, FactorFields, Submit } from './Fields'
import { useTask } from './useTask'
import GoogleButton from './GoogleButton'

export default function RestorePage({ google = false }: { google?: boolean }) {
  const [done, setDone] = useState(false)
  const task = useTask()
  return (
    <AuthFrame title={done ? 'Акаунт відновлено' : 'Відновлення акаунта'}>
      {done ? (
        <p>Тепер можна знову увійти в {brand}.</p>
      ) : (
        <>
          <p>
            Акаунт можна повернути протягом 30 днів після видалення. Квізи
            відновлюються лише протягом першої доби.
          </p>
          <form
            onSubmit={(event) => {
              const field = fieldsOf(event)
              void task.run(
                async () => {
                  const code = field('code').trim()
                  await restoreAccount(
                    {
                      password: google ? undefined : field('password'),
                      code: code || undefined,
                      recovery: !!field('recovery'),
                    },
                    google ? undefined : field('email').trim(),
                  )
                  setDone(true)
                },
                {
                  401: google
                    ? 'Не вдалося відновити акаунт. Перевір другий фактор і знову підтвердь вхід через Google.'
                    : 'Перевір дані, другий фактор і строк відновлення.',
                  409: 'Спочатку вийди з поточного акаунта.',
                },
              )
            }}
          >
            <fieldset disabled={task.pending}>
              {!google && (
                <>
                  <EmailField />
                  <PasswordField />
                </>
              )}
              <FactorFields optional />
              <Submit {...task} label="Відновити акаунт" />
            </fieldset>
          </form>
          {(!google || task.error) && <GoogleButton mode="restore" />}
        </>
      )}
      <Link className="auth-text" to="/login">
        Повернутись до входу
      </Link>
    </AuthFrame>
  )
}
