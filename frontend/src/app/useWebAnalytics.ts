import { useEffect } from 'react'
import type { BeforeSendEvent } from '@vercel/analytics'
import { readConsent } from './usePreferences'

declare const __WEB_ANALYTICS__: boolean
// Динамічні адреси можуть містити ідентифікатори або ключі запрошення.
const pages = new Set(['/', '/privacy', '/cookies', '/terms'])

export function publicPage(event: BeforeSendEvent) {
  if (event.type !== 'pageview' || !readConsent()?.analytics) return null
  try {
    const url = new URL(event.url, location.origin)
    if (
      url.origin !== location.origin ||
      !pages.has(url.pathname) ||
      url.pathname !== location.pathname
    )
      return null
    return { type: event.type, url: location.origin + url.pathname }
  } catch {
    return null
  }
}

export function useWebAnalytics(path: string, allowed: boolean) {
  useEffect(() => {
    if (!__WEB_ANALYTICS__ || !allowed || !pages.has(path)) return
    let current = true
    async function visit() {
      const { inject, pageview } = await import('@vercel/analytics')
      if (!current || location.pathname !== path || !readConsent()?.analytics)
        return
      inject({
        framework: 'react',
        mode: 'production',
        disableAutoTrack: true,
        beforeSend: (event) => (current ? publicPage(event) : null),
      })
      pageview({ path, route: path })
    }
    // Блокування мережевого запиту не повинно переривати роботу сайту.
    void visit().catch(() => undefined)
    return () => {
      current = false
    }
  }, [path, allowed])
}
