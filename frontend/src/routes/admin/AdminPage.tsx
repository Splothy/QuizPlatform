import { useState, useEffect } from 'react'
import { Link, NavLink, Navigate, Outlet, useMatches } from 'react-router'
import { z } from 'zod'
import { pageTitle } from '../../shared/brand'
import Icon from '../../shared/components/Icon'
import { useAccount } from '../account/useAccount'
import { useAdminQuery } from './adminApi'
import { Data } from './Shared'
import '../login/auth.css'
import './admin.css'

const sections = [
  ['', 'Огляд', 'grid'],
  ['users', 'Користувачі', 'user'],
  ['quizzes', 'Квізи', 'cards'],
  ['games', 'Ігри наживо', 'play'],
  ['reports', 'Скарги', 'flag'],
  ['categories', 'Категорії', 'bookmark'],
  ['proposals', 'Пропозиції', 'plus'],
  ['avatars', 'Аватари', 'image'],
  ['storage', 'Сховище', 'code'],
  ['analytics', 'Аналітика', 'trophy'],
  ['audit', 'Журнал дій', 'history'],
  ['settings', 'Налаштування', 'filters'],
  ['monitoring', 'Моніторинг', 'shield'],
] as const
const restricted = new Set(['settings', 'monitoring'])
export default function AdminPage() {
  const context = useAccount()
  const [notice, setNotice] = useState<{ text: string; path?: string }>()
  useEffect(() => {
    if (!notice) return
    const timer = setTimeout(() => setNotice(undefined), 5000)
    return () => clearTimeout(timer)
  }, [notice])
  const matches = useMatches()
  const path = matches
    .at(-1)
    ?.pathname.split('/')
    .filter(Boolean)
    .at(-1)
    ?.toLowerCase()
  const superAdmin = context.user.role === 'SuperAdmin'
  const section = sections.find(([segment]) => segment === path)
  if (matches.some((match) => match.handle === 'super-only') && !superAdmin)
    return <Navigate to="/admin" replace />
  const title = section?.[1] ?? 'Огляд'
  return (
    <div className="adm">
      <title>{pageTitle(title + ' · Адміністрування')}</title>
      <nav className="adm-nav" aria-label="Адміністрування">
        <strong>
          <Icon name="shield" />
          {context.user.role}
        </strong>
        {sections.map(([segment, label, icon]) =>
          !superAdmin && restricted.has(segment) ? null : (
            <NavLink
              end
              key={segment}
              to={'/admin' + (segment ? '/' + segment : '')}
            >
              <Icon name={icon} />
              {label}
            </NavLink>
          ),
        )}
      </nav>
      <section className="adm-body">
        <h1>{title}</h1>
        <div role="status" className="adm-notice">
          {notice?.path === path && notice?.text}
        </div>
        <Outlet
          context={{
            ...context,
            notify: (text: string) => setNotice({ text, path }),
          }}
        />
      </section>
    </div>
  )
}

const overview = z.object({
  users: z.int(),
  blockedUsers: z.int(),
  quizzes: z.int(),
  liveGames: z.int(),
  pendingCategories: z.int(),
  pendingReviews: z.int(),
})
const cards = [
  ['users', 'Користувачі', 'users', 'user'],
  ['quizzes', 'Квізи', 'quizzes', 'cards'],
  ['liveGames', 'Ігри наживо', 'games', 'play'],
  ['blockedUsers', 'Заблоковані акаунти', 'users?status=blocked', 'shield'],
  ['pendingReviews', 'Квізи на перевірці', 'quizzes?status=review', 'eye'],
  ['pendingCategories', 'Нові пропозиції', 'proposals?status=Pending', 'plus'],
] as const
export function Overview() {
  const stats = useAdminQuery('overview', overview)
  return (
    <Data query={stats}>
      {(data) => (
        <>
          <div className="adm-cards">
            {cards.map(([key, label, to, icon]) => (
              <Link key={key} to={to}>
                <Icon name={icon} />
                <strong>{data[key].toLocaleString('uk-UA')}</strong>
                {label}
              </Link>
            ))}
          </div>
          <div className="adm-links">
            <Link to="reports">
              Розглянути скарги <Icon name="right" />
            </Link>
            <Link to="analytics">
              Аналітика платформи <Icon name="right" />
            </Link>
          </div>
        </>
      )}
    </Data>
  )
}
