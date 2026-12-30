import { sessionQuery } from '../../shared/api/accountApi'
import GoogleAccount from '../account/GoogleAccount'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { FormProvider, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { Link, useSearchParams } from 'react-router'
import {
  getGoogleResult,
  completeGoogle,
  profileSchema,
  type Profile,
} from './authApi'
import AuthFrame from './AuthFrame'
import FactorStep from './FactorStep'
import { Submit } from './Fields'
import ProfileFields from './ProfileFields'
import RestorePage from './RestorePage'
import { useTask } from './useTask'
import { useSignIn } from './useSignIn'
import { brand } from '../../shared/brand'

function GoogleCompletion({
  result,
  flow,
}: {
  result: Awaited<ReturnType<typeof getGoogleResult>>
  flow: ReturnType<typeof useSignIn>
}) {
  const registering = result.mode === 'register'
  const form = useForm<Profile>({
    resolver: zodResolver(profileSchema),
    defaultValues: {
      firstName: result.firstName ?? '',
      lastName: result.lastName ?? '',
      profileType: 'Personal',
    },
  })
  const task = useTask()
  function complete(profile?: Profile) {
    return task.run(
      async () => {
        const next = await completeGoogle(profile)
        try {
          sessionStorage.removeItem('google.return')
        } catch {
          /* Сховище вимкнено */
        }
        await flow.finish(next)
      },
      {
        401: 'Немає прив’язаного акаунта або час входу минув. Повтори вхід чи зареєструйся.',
        409: 'Цей акаунт Google, пошта або нікнейм уже використовується. Зміни нікнейм або увійди.',
      },
    )
  }
  return (
    <AuthFrame title={registering ? 'Заверши реєстрацію' : 'Вхід через Google'}>
      <p>
        {registering
          ? 'Перевір свої дані й обери нікнейм.'
          : `Підтверди вхід у ${brand} з обраним акаунтом Google.`}
      </p>
      <FormProvider {...form}>
        <form
          onSubmit={
            registering
              ? form.handleSubmit(complete)
              : (event) => {
                  event.preventDefault()
                  void complete()
                }
          }
        >
          <fieldset disabled={task.pending}>
            {registering && <ProfileFields />}
            <Submit
              {...task}
              label={registering ? 'Створити акаунт' : 'Продовжити'}
            />
          </fieldset>
        </form>
      </FormProvider>
      <Link className="auth-text" to="/login" replace>
        Інший спосіб входу
      </Link>
    </AuthFrame>
  )
}

export default function GooglePage() {
  const [destination] = useState(() => {
    try {
      return sessionStorage.getItem('google.return') ?? '/'
    } catch {
      return '/'
    }
  })
  const flow = useSignIn(destination)
  const [params] = useSearchParams()
  const session = useQuery({ ...sessionQuery, staleTime: 60000 })
  const problem = params.get('error')
  const ticket = useQuery({
    queryKey: ['google', 'result'],
    queryFn: ({ signal }) => getGoogleResult(signal),
    enabled: !problem && !flow.step,
    gcTime: 0,
    refetchOnWindowFocus: false,
    retry: false,
  })
  if (flow.step) return <FactorStep flow={flow} />
  if (problem || ticket.isError)
    return (
      <AuthFrame title="Вхід через Google">
        <p role="alert">
          {problem === 'unavailable'
            ? 'Вхід через Google поки не налаштовано.'
            : problem === 'cancelled'
              ? 'Вхід через Google скасовано.'
              : 'Не вдалося підтвердити вхід. Спробуй знову.'}
        </p>
        <Link
          className="button primary"
          to={session.data ? '/account/security' : '/login'}
          replace
        >
          {session.data ? 'До безпеки акаунта' : 'Повернутись до входу'}
        </Link>
      </AuthFrame>
    )
  if (ticket.isPending || session.isPending)
    return <p role="status">Перевіряємо відповідь Google…</p>
  const { mode } = ticket.data
  if (
    mode === 'link' ||
    mode === 'password' ||
    mode === 'email-change' ||
    mode === 'delete'
  ) {
    return session.data ? (
      <GoogleAccount mode={mode} user={session.data} />
    ) : (
      <AuthFrame title="Сеанс завершено">
        <Link to="/login">Увійти знову</Link>
      </AuthFrame>
    )
  }
  if (session.data)
    return (
      <AuthFrame title="Ти вже в акаунті">
        <Link to="/account">Мій профіль</Link>
      </AuthFrame>
    )
  return ticket.data.mode === 'restore' ? (
    <RestorePage google />
  ) : (
    <GoogleCompletion result={ticket.data} flow={flow} />
  )
}
