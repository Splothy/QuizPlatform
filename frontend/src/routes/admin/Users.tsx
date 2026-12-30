import { useState } from 'react'
import { Link } from 'react-router'
import { z } from 'zod'
import { profileTypes } from '../../shared/api/accountApi'
import { useAccount } from '../account/useAccount'
import { blockInput, date, field, useAdminQuery } from './adminApi'
import { labels, limitKeys, limitsFrom, overrides, settings } from './limits'
import { Action, BlockFields, Data, List, Reason } from './Shared'

const schema = z.object({
  id: z.guid(),
  firstName: z.string(),
  lastName: z.string(),
  nickname: z.string(),
  email: z.string().nullable(),
  profileType: z.enum(profileTypes),
  role: z.enum(['User', 'Admin', 'SuperAdmin']),
  twoFactorEnabled: z.boolean(),
  blockedUntil: z.string().nullable(),
  blockQuizzes: z.boolean(),
  deletedAt: z.string().nullable(),
  quizzes: z.int(),
  overrides,
})
type User = z.infer<typeof schema>
const profiles = {
  Personal: 'Особистий',
  Teacher: 'Викладач',
  Student: 'Студент',
}
const titles = {
  edit: 'Редагувати профіль',
  limits: 'Персональні ліміти',
  reset: 'Скинути ліміти',
  block: 'Заблокувати',
  unblock: 'Розблокувати',
  role: 'Змінити роль',
  remove: 'Видалити',
  restore: 'Відновити',
}
type Selection =
  | { mode: keyof typeof titles; user: User }
  | { mode: 'invite'; user?: undefined }

function Profile({ user }: { user?: User }) {
  return (
    <>
      {!user && (
        <>
          <p>
            На пошту надійде код запрошення. Користувач сам встановить пароль.
          </p>
          <label>
            Електронна пошта
            <input name="email" type="email" required maxLength={254} />
          </label>
        </>
      )}
      <label>
        Ім’я
        <input
          name="firstName"
          defaultValue={user?.firstName}
          required
          maxLength={100}
        />
      </label>
      <label>
        Прізвище
        <input
          name="lastName"
          defaultValue={user?.lastName}
          required
          maxLength={100}
        />
      </label>
      <label>
        Нікнейм
        <input name="nickname" defaultValue={user?.nickname} required />
      </label>
      <label>
        Тип профілю
        <select name="profileType" defaultValue={user?.profileType}>
          {profileTypes.map((type) => (
            <option value={type} key={type}>
              {profiles[type]}
            </option>
          ))}
        </select>
      </label>
    </>
  )
}
function Limits({ user, close }: { user: User; close: () => void }) {
  const query = useAdminQuery('settings', settings)
  const superAdmin = useAccount().user.role === 'SuperAdmin'
  return (
    <Action
      title={titles.limits}
      close={close}
      disabled={!query.isSuccess}
      build={(form) => ({
        method: 'PUT',
        path: '/admin/users/' + user.id + '/limits',
        data: limitsFrom(form),
      })}
    >
      <strong>{user.nickname}</strong>
      <p>Порожнє поле повертає загальне значення.</p>
      <Data query={query}>
        {(s) =>
          limitKeys.map((k) => (
            <label key={k}>
              {labels[k]}
              {!superAdmin && ' · до ' + s.adminMaximum[k]}
              <input
                name={k}
                type="number"
                min="1"
                max={superAdmin ? 2147483647 : s.adminMaximum[k]}
                placeholder={String(s.defaults[k])}
                defaultValue={user.overrides[k] ?? ''}
              />
            </label>
          ))
        }
      </Data>
    </Action>
  )
}
function Manage({
  selection,
  close,
}: {
  selection: Selection
  close: () => void
}) {
  const { mode, user } = selection
  if (mode === 'limits') return <Limits user={user} close={close} />
  const title = mode === 'invite' ? 'Запросити користувача' : titles[mode]
  const role = user?.role === 'User' ? 'Admin' : 'User'
  return (
    <Action
      title={title}
      close={close}
      submit={mode === 'edit' ? 'Зберегти' : title}
      build={(form) => {
        const path = '/admin/users/' + user?.id
        if (mode === 'edit' || mode === 'invite') {
          const profile = Object.fromEntries(
            ['firstName', 'lastName', 'nickname', 'profileType'].map((key) => [
              key,
              field(form, key),
            ]),
          )
          return mode === 'invite'
            ? {
                path: '/admin/users',
                data: { email: field(form, 'email'), profile },
              }
            : { method: 'PUT', path, data: profile }
        }
        if (mode === 'role')
          return { method: 'PUT', path: path + '/role', data: { role } }
        if (mode === 'remove' || mode === 'reset')
          return {
            method: 'DELETE',
            path: mode === 'reset' ? path + '/limits' : path,
          }
        return {
          path: path + '/' + mode,
          data: mode === 'block' ? blockInput(form) : undefined,
        }
      }}
    >
      {user && (
        <strong>
          {user.nickname} · {user.email}
        </strong>
      )}
      {(mode === 'edit' || mode === 'invite') && <Profile user={user} />}
      {mode === 'block' && (
        <>
          <Reason />
          <BlockFields />
        </>
      )}
      {mode === 'role' && (
        <p>
          Нова роль — {role}. Поточні сеанси буде завершено. Для Admin
          обов’язкова двофакторна автентифікація.
        </p>
      )}
      {mode === 'reset' && (
        <p>Усі персональні ліміти повернуться до загальних значень.</p>
      )}
      {mode === 'remove' && (
        <p>
          Квізи буде остаточно видалено через 24 години, акаунт — через 30 днів.
        </p>
      )}
      {mode === 'restore' && (
        <p>
          Квізи, вилучені разом з акаунтом, можна повернути лише протягом першої
          доби.
        </p>
      )}
      {mode === 'unblock' && (
        <p>Окремі блокування квізів залишаться чинними.</p>
      )}
    </Action>
  )
}

export default function Users() {
  const { user: actor } = useAccount()
  const [selection, setSelection] = useState<Selection>()
  const superAdmin = actor.role === 'SuperAdmin'
  return (
    <>
      <List
        path="users"
        schema={schema}
        search="Ім’я, нікнейм або пошта"
        filters={{
          role: {
            '': 'Усі ролі',
            User: 'User',
            Admin: 'Admin',
            SuperAdmin: 'SuperAdmin',
          },
          status: {
            '': 'Усі стани',
            active: 'Активні',
            blocked: 'Заблоковані',
            deleted: 'Видалені',
          },
        }}
        actions={
          <button
            className="button primary"
            onClick={() => setSelection({ mode: 'invite' })}
          >
            Запросити
          </button>
        }
      >
        {(user) => {
          const allowed =
            user.id !== actor.id &&
            (user.role === 'User' || (superAdmin && user.role === 'Admin'))
          const button = (mode: keyof typeof titles) => (
            <button onClick={() => setSelection({ mode, user })}>
              {titles[mode]}
            </button>
          )
          return (
            <>
              <div>
                <h3>
                  {user.nickname} <span>{user.role}</span>
                </h3>
                <p>
                  {user.firstName} {user.lastName} · {user.email}
                </p>
                <small>
                  {profiles[user.profileType]} · 2FA{' '}
                  {user.twoFactorEnabled ? 'увімкнено' : 'вимкнено'}
                </small>
                {user.deletedAt ? (
                  <p>Видалено {date(user.deletedAt)}</p>
                ) : (
                  user.blockedUntil && (
                    <p>
                      Блокування{' '}
                      {user.blockedUntil.startsWith('9999')
                        ? 'безстрокове'
                        : 'до ' + date(user.blockedUntil)}
                      {user.blockQuizzes && ' разом із квізами'}
                    </p>
                  )
                )}
                <div className="adm-links">
                  <Link to={'/admin/quizzes?ownerId=' + user.id}>
                    Квізи ({user.quizzes})
                  </Link>
                  <Link to={'/admin/audit?targetId=' + user.id}>
                    Історія змін
                  </Link>
                  {user.role !== 'User' && (
                    <Link to={'/admin/audit?actorId=' + user.id}>
                      Дії адміністратора
                    </Link>
                  )}
                </div>
              </div>
              {allowed &&
                (user.deletedAt ? (
                  button('restore')
                ) : (
                  <details>
                    <summary>Керувати</summary>
                    {button('edit')}
                    {button('limits')}
                    {Object.values(user.overrides).some((v) => v !== null) &&
                      button('reset')}
                    {superAdmin && button('role')}
                    {button(user.blockedUntil ? 'unblock' : 'block')}
                    {button('remove')}
                  </details>
                ))}
            </>
          )
        }}
      </List>
      {selection && (
        <Manage selection={selection} close={() => setSelection(undefined)} />
      )}
    </>
  )
}
