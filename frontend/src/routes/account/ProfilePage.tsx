import { useState } from 'react'
import { FormProvider, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { sessionQuery } from '../../shared/api/accountApi'
import { request } from '../../shared/api/httpClient'
import { pageTitle } from '../../shared/brand'
import Avatar from '../../shared/components/Avatar'
import { useUnsaved } from '../../app/useUnsaved'
import { profileSchema, type Profile } from '../login/authApi'
import ProfileFields from '../login/ProfileFields'
import { useTask } from '../login/useTask'
import { useAccount } from './useAccount'
const avatars = [
  'Жовтий смайлик',
  'Коралова зірка',
  'Бузковий квадрат',
  'М’ятний кіт',
]
export default function ProfilePage() {
  const { user } = useAccount()
  const [avatar, setAvatar] = useState(user.avatar)
  const [saved, setSaved] = useState(false)
  const client = useQueryClient()
  const form = useForm<Profile>({
    defaultValues: {
      firstName: user.firstName,
      lastName: user.lastName,
      nickname: user.nickname,
      profileType: user.profileType,
    },
    resolver: zodResolver(profileSchema),
  })
  const task = useTask()
  const dirty = form.formState.isDirty || avatar !== user.avatar
  useUnsaved(dirty)
  function save(values: Profile) {
    return task.run(
      async () => {
        const data = { ...values, avatar }
        await request('/auth/me', { method: 'PUT', data })
        await client.cancelQueries({ queryKey: sessionQuery.queryKey })
        client.setQueryData(sessionQuery.queryKey, (old) =>
          old?.id === user.id ? { ...old, ...data } : old,
        )
        form.reset(values)
        setSaved(true)
      },
      { 409: 'Цей нікнейм уже зайнятий. Вибери інший.' },
    )
  }
  return (
    <>
      <title>{pageTitle('Мій профіль')}</title>
      <h1>Мій профіль</h1>
      <FormProvider {...form}>
        <form
          onSubmit={form.handleSubmit(save)}
          onChange={() => setSaved(false)}
        >
          <fieldset className="account-fields" disabled={task.pending}>
            <fieldset className="avatars">
              <legend>Аватар</legend>
              {avatars.map((name, index) => (
                <label key={name}>
                  <input
                    type="radio"
                    name="avatar"
                    checked={avatar === index}
                    onChange={() => setAvatar(index)}
                    aria-label={name}
                  />
                  <Avatar value={index} size={56} />
                </label>
              ))}
            </fieldset>
            <ProfileFields suggest={false} />
            <div className="profile-email">
              <div>
                <strong>Електронна пошта</strong>
                <p>{user.email}</p>
              </div>
              <Link
                to="/account/security"
                state={{ changeEmail: true }}
                className="auth-text"
              >
                Змінити пошту
              </Link>
            </div>
            <div className="account-actions">
              <button
                className="button primary"
                disabled={!dirty || task.pending}
              >
                {task.pending ? 'Збереження…' : 'Зберегти зміни'}
              </button>
              {saved && !dirty && <p role="status">Зміни збережено</p>}
              {task.error && <p role="alert">{task.error}</p>}
            </div>
          </fieldset>
        </form>
      </FormProvider>
    </>
  )
}
