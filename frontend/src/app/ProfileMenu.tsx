import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useLocation } from 'react-router'
import { z } from 'zod'
import type { Account } from '../shared/api/accountApi'
import { get } from '../shared/api/httpClient'
import Avatar from '../shared/components/Avatar'
import Icon from '../shared/components/Icon'
import AccountNav from '../shared/components/AccountNav'
const countSchema = z.object({ count: z.int().nonnegative() })
export default function ProfileMenu({ user }: { user: Account }) {
  const client = useQueryClient()
  const { pathname, key } = useLocation()
  const [menuKey, setMenuKey] = useState<string>()
  const open = menuKey === key
  const container = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const last = useRef(pathname)
  const { data: count, refetch } = useQuery({
    queryKey: ['notifications', user.id, 'count'],
    queryFn: async ({ signal }) =>
      countSchema.parse(await get('/notifications/unread-count', signal)).count,
    refetchOnWindowFocus: false,
    staleTime: Infinity,
    gcTime: 0,
  })
  useEffect(() => {
    if (last.current !== pathname) {
      last.current = pathname
      void refetch()
    }
  }, [pathname, refetch])
  useEffect(() => {
    if (!open) return
    function close(event: Event) {
      if (
        event.target instanceof Node &&
        !container.current?.contains(event.target)
      )
        setMenuKey(undefined)
    }
    document.addEventListener('pointerdown', close)
    document.addEventListener('focusin', close)
    return () => {
      document.removeEventListener('pointerdown', close)
      document.removeEventListener('focusin', close)
    }
  }, [open])
  return (
    <>
      <Link
        className="notice-link"
        to="/account/notifications"
        aria-label={count ? 'Сповіщення, непрочитаних ' + count : 'Сповіщення'}
        onClick={() => {
          if (pathname === '/account/notifications')
            void client.invalidateQueries({
              queryKey: ['notifications', user.id],
            })
        }}
      >
        <Icon name="bell" />
        {!!count && <b>{count > 99 ? '99+' : count}</b>}
      </Link>
      <div
        className="profile-menu"
        ref={container}
        onKeyDown={(event) => {
          if (event.key === 'Escape') {
            setMenuKey(undefined)
            trigger.current?.focus()
          }
        }}
      >
        <button
          type="button"
          aria-label={'Меню профілю ' + user.nickname}
          aria-expanded={open}
          ref={trigger}
          onClick={() => setMenuKey(open ? undefined : key)}
        >
          <Avatar value={user.avatar} size={35} />
          <span className="account-name">{user.nickname}</span>
        </button>
        {open && (
          <div className="profile-dropdown">
            <AccountNav admin={user.role !== 'User'} />
          </div>
        )}
      </div>
    </>
  )
}
