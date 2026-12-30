import { useState } from 'react'
import { useNavigate } from 'react-router'
import { HttpError } from '../../shared/api/httpClient'
import AuthFrame from './AuthFrame'
import { CodeField, PasswordField, Submit } from './Fields'
import { useTask } from './useTask'
import { verifyEmail } from './authApi'
import { fieldsOf } from './fieldsOf'

export default function InvitationPage() {
  const [conflict, setConflict] = useState<{
    requestId: string
    continuation: string
  }>()
  const task = useTask()
  const navigate = useNavigate()
  return (
    <AuthFrame title="Запрошення">
      <p>
        {conflict
          ? 'Цей нікнейм уже зайнятий. Обери інший.'
          : 'Введи номер заявки та шестизначний код із листа. Код діє 10 хвилин.'}
      </p>
      <form
        key={conflict ? 'nickname' : 'invitation'}
        onSubmit={(event) => {
          const field = fieldsOf(event)
          const id = conflict?.requestId ?? field('requestId').trim()
          const input = conflict
            ? {
                continuation: conflict.continuation,
                nickname: field('nickname').trim(),
              }
            : { code: field('code'), password: field('password') }
          void task.run(
            async () => {
              try {
                await verifyEmail(id, input)
                await navigate('/login', {
                  replace: true,
                  state: {
                    message: 'Акаунт створено. Увійди зі своїм паролем.',
                  },
                })
              } catch (e) {
                if (
                  e instanceof HttpError &&
                  e.status === 409 &&
                  e.problem.error === 'nickname_taken' &&
                  e.problem.requestId === id &&
                  e.problem.continuation
                ) {
                  setConflict({
                    requestId: id,
                    continuation: e.problem.continuation,
                  })
                  return
                }
                throw e
              }
            },
            {
              400: 'Перевір введені дані й термін дії запрошення.',
              409: 'Акаунт уже існує.',
            },
          )
        }}
      >
        <fieldset disabled={task.pending}>
          {conflict ? (
            <label className="auth-field">
              Нікнейм
              <input name="nickname" required />
            </label>
          ) : (
            <>
              <label className="auth-field">
                Номер заявки
                <input name="requestId" required autoComplete="off" />
              </label>
              <CodeField />
              <PasswordField fresh label="Пароль (від 12 символів)" />
            </>
          )}
          <Submit {...task} label="Створити акаунт" />
        </fieldset>
      </form>
    </AuthFrame>
  )
}
