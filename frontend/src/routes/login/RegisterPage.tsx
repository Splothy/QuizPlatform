import { fieldsOf } from './fieldsOf'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { FormProvider, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import type { z } from 'zod'
import { HttpError } from '../../shared/api/httpClient'
import {
  registerAccount,
  signupSchema,
  verifyEmail,
  type Registration,
} from './authApi'
import AuthFrame from './AuthFrame'
import { CodeField, PasswordField, Submit } from './Fields'
import GoogleButton from './GoogleButton'
import ProfileFields from './ProfileFields'
import ResendButton from './ResendButton'
import { useTask } from './useTask'

type Challenge = { requestId: string; continuation?: string }

export default function RegisterPage() {
  const [params] = useSearchParams()
  const login = '/login' + (params.size ? '?' + params : '')
  const [challenge, setChallenge] = useState<Challenge>()
  const [done, setDone] = useState(false)
  const form = useForm<z.infer<typeof signupSchema>>({
    resolver: zodResolver(signupSchema),
    defaultValues: { profileType: 'Personal' },
  })
  const {
    register,
    formState: { errors },
    handleSubmit,
    getValues,
    reset,
  } = form
  const task = useTask()

  function send({
    email,
    password,
    firstName,
    lastName,
    profileType,
    nickname,
  }: Registration) {
    return task.run(
      async () => {
        const requestId = await registerAccount({
          email,
          password,
          firstName,
          lastName,
          profileType,
          nickname,
        })
        setChallenge({ requestId })
      },
      {
        403: 'Реєстрацію тимчасово закрито.',
        409: 'Ця пошта вже використовується. Увійди у свій акаунт.',
        429: 'Зачекай хвилину перед повторним запитом.',
        503: 'Зараз не вдалося надіслати лист. Спробуй пізніше.',
      },
    )
  }

  if (done)
    return (
      <AuthFrame title="Пошту підтверджено">
        <p>Акаунт створено. Тепер увійди з поштою та паролем.</p>
        <Link className="button primary" to={login} replace>
          Увійти
        </Link>
      </AuthFrame>
    )

  if (challenge) {
    const { requestId, continuation } = challenge
    return (
      <AuthFrame title={continuation ? 'Обери інший нікнейм' : 'Перевір пошту'}>
        <p>
          {continuation ? (
            'Пошту підтверджено, але цей нікнейм уже зайнятий. Введи інший.'
          ) : (
            <>
              Ми надіслали шестизначний код на{' '}
              <strong>{getValues('email')}</strong>. Він діє 10 хвилин.
            </>
          )}
        </p>
        <form
          key={continuation ?? requestId}
          onSubmit={(event) => {
            const field = fieldsOf(event)
            const input = continuation
              ? { continuation, nickname: field('nickname').trim() }
              : { code: field('code') }
            void task.run(
              async () => {
                try {
                  await verifyEmail(requestId, input)
                  reset()
                  setChallenge(undefined)
                  setDone(true)
                } catch (e) {
                  if (
                    e instanceof HttpError &&
                    e.status === 409 &&
                    e.problem.error === 'nickname_taken' &&
                    e.problem.requestId === requestId &&
                    e.problem.continuation
                  ) {
                    setChallenge({
                      requestId,
                      continuation: e.problem.continuation,
                    })
                    return
                  }
                  throw e
                }
              },
              {
                400: continuation
                  ? 'Перевір нікнейм або розпочни реєстрацію заново.'
                  : 'Код неправильний або його строк дії минув.',
                409: 'Акаунт із цією поштою вже існує.',
              },
            )
          }}
        >
          <fieldset disabled={task.pending}>
            {continuation ? (
              <label className="auth-field">
                Новий нікнейм
                <input
                  name="nickname"
                  required
                  pattern=".*\S.*"
                  autoComplete="nickname"
                />
              </label>
            ) : (
              <CodeField />
            )}
            <Submit
              {...task}
              label={
                continuation ? 'Завершити реєстрацію' : 'Підтвердити пошту'
              }
            />
            {!continuation && (
              <ResendButton
                key={requestId}
                onClick={() => void handleSubmit(send)()}
              />
            )}
            <button
              className="auth-text"
              type="button"
              onClick={() => setChallenge(undefined)}
            >
              Змінити дані
            </button>
          </fieldset>
        </form>
      </AuthFrame>
    )
  }
  return (
    <AuthFrame title="Реєстрація">
      <FormProvider {...form}>
        <form onSubmit={handleSubmit(send)} noValidate>
          <fieldset disabled={task.pending}>
            <ProfileFields />
            <label className="auth-field">
              Електронна пошта
              <input
                id="email"
                type="email"
                required
                autoComplete="email"
                maxLength={254}
                placeholder="name@example.com"
                {...register('email')}
              />
              {errors.email && (
                <small role="alert">{errors.email.message}</small>
              )}
            </label>
            <PasswordField
              fresh
              placeholder="Від 12 символів"
              error={errors.password?.message}
              {...register('password')}
            />
            <PasswordField
              label="Повтори пароль"
              fresh
              error={errors.confirm?.message}
              {...register('confirm')}
            />
            <Submit {...task} label="Створити акаунт" />
          </fieldset>
        </form>
      </FormProvider>
      <GoogleButton mode="register" />
      <p className="auth-note">
        Уже є акаунт? <Link to={login}>Увійти</Link>
      </p>
    </AuthFrame>
  )
}
