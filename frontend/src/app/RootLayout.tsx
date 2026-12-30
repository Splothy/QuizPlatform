import { useWebAnalytics } from './useWebAnalytics'
import { UnsavedProvider } from './unsaved'
import { useEffect, useRef, useState } from 'react'
import { Outlet, useLocation } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { clearSession } from '../shared/utils/session'
import { sessionQuery } from '../shared/api/accountApi'
import { usePreferences } from './usePreferences'
import SiteFooter from './SiteFooter'
import SiteHeader from './SiteHeader'

export default function RootLayout() {
  const { pathname, hash, key } = useLocation()
  const { theme, toggleTheme, bookmarks, toggleBookmark, ...preferences } =
    usePreferences()
  useWebAnalytics(
    pathname,
    preferences.consent?.analytics === true && !preferences.unavailable,
  )
  const [open, setOpen] = useState(false)
  const main = useRef<HTMLElement>(null)
  const home = pathname === '/'
  const client = useQueryClient()
  useEffect(() => {
    if (typeof BroadcastChannel === 'undefined') return
    const channel = new BroadcastChannel('quiboo-session')
    channel.onmessage = ({ data }) => {
      if (typeof data?.signedOut === 'string')
        window.dispatchEvent(
          new CustomEvent('quiboo-signout', { detail: data.signedOut }),
        )
      clearSession(client, false)
      void client.invalidateQueries({ queryKey: sessionQuery.queryKey })
    }
    return () => channel.close()
  }, [client])
  useEffect(() => {
    const catalog =
      hash === '#catalog' ? document.getElementById('catalog') : null
    if (catalog && catalog.contains(document.activeElement)) return
    if (catalog) {
      catalog.focus({ preventScroll: true })
      catalog.scrollIntoView?.()
    } else if (
      document.activeElement === document.body ||
      !main.current?.contains(document.activeElement)
    ) {
      main.current?.focus({ preventScroll: true })
      document.documentElement.scrollTop = 0
    }
  }, [key, hash])
  return (
    <UnsavedProvider>
      <div className="site" data-theme={theme}>
        <a href="#main" className="skip">
          Перейти до вмісту
        </a>
        <SiteHeader dark={theme === 'dark'} onThemeChange={toggleTheme} />
        <main
          id="main"
          ref={main}
          tabIndex={-1}
          className={home ? '' : 'container stage'}
        >
          <Outlet
            context={{
              theme,
              toggleTheme,
              openSettings: () => setOpen(true),
              bookmarks,
              toggleBookmark,
              consent: preferences.consent,
              saveConsent: preferences.saveConsent,
            }}
          />
        </main>
        <SiteFooter {...preferences} open={open} setOpen={setOpen} />
      </div>
    </UnsavedProvider>
  )
}
