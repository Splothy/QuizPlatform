import { Outlet } from 'react-router'
import AccountNav from '../../shared/components/AccountNav'
import Avatar from '../../shared/components/Avatar'
import { useAccount } from './useAccount'
import '../login/auth.css'
import './account.css'

const roles = {
  User: 'Користувач',
  Admin: 'Адміністратор',
  SuperAdmin: 'Суперадміністратор',
}
const profiles = {
  Personal: 'Особистий',
  Student: 'Студент',
  Teacher: 'Учитель',
}
export default function AccountLayout() {
  const context = useAccount()
  const { user } = context
  return (
    <div className="account">
      <nav aria-label="Особистий кабінет">
        <div className="account-card">
          <Avatar value={user.avatar} size={86} />
          <div>
            <strong>{user.nickname}</strong>
            <p>
              <span>{profiles[user.profileType]}</span> ·{' '}
              <span>{roles[user.role]}</span>
            </p>
          </div>
        </div>
        <AccountNav admin={user.role !== 'User'} />
      </nav>
      <section className="account-panel">
        <Outlet context={context} />
      </section>
    </div>
  )
}
