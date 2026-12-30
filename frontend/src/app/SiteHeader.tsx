import { useContext } from 'react'
import { confirmLeave, UnsavedContext } from './useUnsaved'
import ProfileMenu from './ProfileMenu'
import { Link, useMatch, useNavigate } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { logout, sessionQuery } from '../shared/api/accountApi'
import Icon from '../shared/components/Icon'
import { brand } from '../shared/brand'
import { clearSession } from '../shared/utils/session'
import { hasDrafts, forgetDrafts } from '../shared/utils/localDrafts'

type Props = { dark: boolean; onThemeChange: () => void }

export default function SiteHeader({ dark, onThemeChange }: Props) {
  const dirtyRef = useContext(UnsavedContext)
  const client = useQueryClient()
  const navigate = useNavigate()
  const login = useMatch('/login')
  const session = useQuery({ ...sessionQuery, staleTime: 60_000 })
  const signOut = useMutation({
    mutationFn: async (owner: string) => {
      if (
        !confirmLeave(
          dirtyRef.current || (await hasDrafts(owner).catch(() => false)),
        )
      )
        return false
      await logout()
      return true
    },
    onSuccess: async (ok, owner) => {
      if (!ok) return
      dirtyRef.current = false
      await forgetDrafts(owner).catch(() => {})
      await navigate('/', { replace: true, flushSync: true })
      clearSession(client, true, owner)
    },
  })
  return (
    <header className="site-header">
      <nav className="container header-content" aria-label="Головна навігація">
        <Link className="brand" to="/" translate="no">
          <img src="/logo.svg" alt="" width="40" height="40" />
          {brand}
        </Link>
        <Link to="/#catalog" aria-label="Каталог">
          <Icon name="grid" />
          <span>Каталог</span>
        </Link>
        <button
          type="button"
          className="icon-button"
          onClick={onThemeChange}
          aria-label="Темна тема"
          aria-pressed={dark}
          title={dark ? 'Увімкнути світлу тему' : 'Увімкнути темну тему'}
        >
          <Icon name={dark ? 'sun' : 'moon'} />
        </button>
        {session.data ? (
          <>
            <ProfileMenu user={session.data} key={session.data.id} />
            <button
              type="button"
              aria-label="Вийти"
              disabled={signOut.isPending}
              onClick={() => {
                if (session.data) signOut.mutate(session.data.id)
              }}
            >
              <Icon name="logout" />
              <span>Вийти</span>
            </button>
          </>
        ) : (
          !login && (
            <Link to="/login" aria-label="Увійти">
              <Icon name="user" />
              <span>Увійти</span>
            </Link>
          )
        )}
      </nav>
      {signOut.isError && (
        <p role="alert" className="container">
          Не вдалося вийти
        </p>
      )}
    </header>
  )
}
