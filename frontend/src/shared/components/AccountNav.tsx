import { NavLink } from 'react-router'
import Icon from './Icon'
const links = [
  ['/account', 'user', 'Мій профіль'],
  ['/account/quizzes', 'cards', 'Мої квізи'],
  ['/account/media', 'image', 'Медіатека'],
  ['/?saved=true#catalog', 'bookmark', 'Збережені'],
  ['/account/history', 'history', 'Історія'],
  ['/account/notifications', 'bell', 'Сповіщення'],
  ['/account/security', 'shield', 'Безпека'],
  ['/account/preferences', 'filters', 'Налаштування'],
] as const
export default function AccountNav({ admin }: { admin: boolean }) {
  return (
    <div className="account-links">
      {links.map(([to, icon, text]) => (
        <NavLink
          end
          key={to}
          to={to}
          className={({ isActive }) =>
            isActive && to.startsWith('/account') ? 'selected' : ''
          }
        >
          <Icon name={icon} />
          {text}
        </NavLink>
      ))}
      {admin && (
        <NavLink to="/admin">
          <Icon name="grid" />
          Адміністрування
        </NavLink>
      )}
    </div>
  )
}
