import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { z } from 'zod'
import type { Account } from '../../shared/api/accountApi'
import { get, post } from '../../shared/api/httpClient'
import RequestError from '../../shared/components/RequestError'
import { FactorFields, CodeField, PasswordField, Submit } from '../login/Fields'
import GoogleButton from '../login/GoogleButton'
import { fieldsOf } from '../login/fieldsOf'
import { useTask } from '../login/useTask'
import { useEndSession } from './useEndSession'
import ResendButton from '../login/ResendButton'

type Props = {
  user: Account
  mode: 'delete' | 'email-change'
  google?: boolean
}
const preview = z.object({
  owner: z.boolean(),
  activeGameOrAttempt: z.boolean(),
  canDelete: z.boolean(),
  quizzesToTrash: z.int(),
  alreadyInTrash: z.int(),
  quizRecoveryHours: z.int(),
  accountRecoveryDays: z.int(),
})
const sent = z.object({ requestId: z.guid() })
type Challenge = { id: string; address: string }

function EmailCodes({
  challenge,
  user,
  restart,
}: {
  challenge: Challenge
  user: Account
  restart: () => void
}) {
  const task = useTask()
  const end = useEndSession(user.id)
  return (
    <>
      <p>
        Введи обидва коди протягом 10 хвилин у цій вкладці. Після зміни пошти
        увійди знову.
      </p>
      <form
        onSubmit={(e) => {
          const field = fieldsOf(e)
          void task.run(
            async () => {
              await post('/auth/me/email/confirm', {
                requestId: challenge.id,
                oldCode: field('oldCode'),
                newCode: field('newCode'),
              })
              await end('Пошту змінено. Увійди з новою адресою.')
            },
            {
              400: 'Перевір обидва коди та строк їхньої дії.',
              409: 'Ця адреса недоступна. Почни зміну пошти знову.',
            },
          )
        }}
      >
        <fieldset disabled={task.pending}>
          <CodeField
            name="oldCode"
            label={'Код зі старої пошти ' + user.email}
          />
          <CodeField
            name="newCode"
            label={'Код із нової пошти ' + challenge.address}
          />
          <Submit {...task} label="Підтвердити зміну пошти" />
          <ResendButton
            label="Запросити нові коди з повторним підтвердженням"
            onClick={restart}
          />
        </fieldset>
      </form>
    </>
  )
}

export default function AccountProof({ user, mode, google = false }: Props) {
  const removing = mode === 'delete'
  const end = useEndSession(user.id)
  const task = useTask()
  const [challenge, setChallenge] = useState<Challenge>()
  const [consumed, setConsumed] = useState(false)
  const deletion = useQuery({
    queryKey: ['deletion', user.id],
    queryFn: async ({ signal }) =>
      preview.parse(await get('/auth/me/deletion', signal)),
    enabled: removing,
    gcTime: 0,
  })
  const info = deletion.data
  if (removing) {
    if (deletion.isError)
      return (
        <RequestError
          error={deletion.error}
          onRetry={() => void deletion.refetch()}
        />
      )
    if (!info) return <p role="status">Перевіряємо обмеження…</p>
    if (!info.canDelete || info.owner || info.activeGameOrAttempt)
      return (
        <p role="alert">
          {info.owner
            ? 'Акаунт власника платформи видалити не можна.'
            : 'Спочатку заверши активну гру або спробу.'}
        </p>
      )
  }
  if (challenge)
    return (
      <EmailCodes
        user={user}
        challenge={challenge}
        restart={() => setChallenge(undefined)}
      />
    )
  const showProof = google ? !consumed : user.hasPassword
  return (
    <>
      {removing && info ? (
        <>
          <p>
            Акаунт можна відновити протягом {info.accountRecoveryDays} днів.
            Твої квізи ({info.quizzesToTrash}) та їхні результати буде остаточно
            видалено через {info.quizRecoveryHours} год.
          </p>
          <p>
            Якщо відновиш акаунт до цього строку, квізи повернуться. Для квізів,
            які вже в кошику ({info.alreadyInTrash}), строк не зміниться.
          </p>
          <p>
            У чужих квізах залишаться твої результати та ім’я з прізвищем у
            приватних звітах. Копії збережуть авторство.
          </p>
        </>
      ) : (
        <p>
          Надішлемо коди на {user.email} та нову адресу.
          {user.googleLinked ? ' Прив’язаний Google залишиться тим самим.' : ''}
        </p>
      )}
      {showProof ? (
        <form
          onSubmit={(e) => {
            const field = fieldsOf(e)
            const proof = {
              ...(!google && { password: field('password') }),
              ...(user.twoFactorEnabled && {
                code: field('code').trim(),
                recovery: !!field('recovery'),
              }),
            }
            void task.run(
              async () => {
                try {
                  if (removing) {
                    await post('/auth/me/delete', {
                      confirm: !!field('confirm'),
                      proof,
                    })
                    await end(
                      'Акаунт видалено. Відновити доступ можна протягом 30 днів.',
                    )
                  } else {
                    const address = field('newEmail').trim()
                    const { requestId } = sent.parse(
                      await post('/auth/me/email', {
                        newEmail: address,
                        proof,
                      }),
                    )
                    setChallenge({ id: requestId, address })
                  }
                } finally {
                  if (google) setConsumed(true)
                }
              },
              {
                400: 'Перевір введені дані.',
                401: 'Не вдалося підтвердити особу. Перевір дані та спробуй знову.',
                409: removing
                  ? 'Заверши активну гру або спробу.'
                  : 'Адреса недоступна. Вибери іншу пошту.',
              },
            )
          }}
        >
          <fieldset disabled={task.pending}>
            {!removing && (
              <label className="auth-field">
                Нова пошта
                <input
                  type="email"
                  name="newEmail"
                  required
                  maxLength={254}
                  autoComplete="email"
                />
              </label>
            )}
            {!google && <PasswordField label="Поточний пароль" />}
            {user.twoFactorEnabled && <FactorFields />}
            {removing && (
              <label className="factor-switch">
                <input name="confirm" type="checkbox" required />
                Розумію наслідки видалення акаунта
              </label>
            )}
            <Submit
              {...task}
              label={removing ? 'Видалити акаунт' : 'Надіслати коди'}
            />
          </fieldset>
        </form>
      ) : (
        task.error && <p role="alert">{task.error}</p>
      )}
      {user.googleLinked && (!google || consumed) && (
        <GoogleButton mode={mode} alternative={showProof} />
      )}
    </>
  )
}
