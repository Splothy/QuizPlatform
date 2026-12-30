import { useState } from 'react'
import { useNavigate, Link } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { sessionQuery, type Account } from '../../shared/api/accountApi'
import { post } from '../../shared/api/httpClient'
import AuthFrame from '../login/AuthFrame'
import { fieldsOf } from '../login/fieldsOf'
import { PasswordField, Submit } from '../login/Fields'
import { useTask } from '../login/useTask'
import AccountProof from './AccountProof'
import { useEndSession } from './useEndSession'

const titles = {
  link: 'Прив’язка Google',
  password: 'Створення пароля',
  delete: 'Видалення акаунта',
  'email-change': 'Зміна пошти',
}
export default function GoogleAccount({
  user,
  mode,
}: {
  user: Account
  mode: keyof typeof titles
}) {
  const task = useTask()
  const client = useQueryClient()
  const navigate = useNavigate()
  const end = useEndSession(user.id)
  const [mismatch, setMismatch] = useState(false)
  return (
    <AuthFrame title={titles[mode]}>
      {mode === 'email-change' || mode === 'delete' ? (
        <AccountProof user={user} mode={mode} google />
      ) : (
        <form
          onSubmit={(e) => {
            const field = fieldsOf(e)
            const password = field('password')
            setMismatch(password !== field('confirm'))
            if (password !== field('confirm')) return
            void task.run(
              async () => {
                if (mode === 'password') {
                  await post('/auth/google/password', { password })
                  await end('Пароль створено. Увійди знову.')
                } else {
                  await post('/auth/google/complete')
                  await client.invalidateQueries({
                    queryKey: sessionQuery.queryKey,
                  })
                  await navigate('/account/security', { replace: true })
                }
              },
              {
                401: 'Підтвердь Google ще раз.',
                409: 'Ця пошта або акаунт Google уже використовується.',
              },
            )
          }}
        >
          <fieldset disabled={task.pending}>
            {mode === 'password' ? (
              <>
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
              </>
            ) : (
              <p>
                Дозволити вхід через обраний Google до профілю {user.nickname} (
                {user.email})?
              </p>
            )}
            <Submit
              {...task}
              label={
                mode === 'password' ? 'Створити пароль' : 'Прив’язати Google'
              }
            />
          </fieldset>
        </form>
      )}
      <Link to="/account/security" replace>
        До безпеки акаунта
      </Link>
    </AuthFrame>
  )
}
