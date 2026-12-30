export function safeRedirect(to: string | null) {
  if (!to?.startsWith('/') || to.startsWith('//')) return '/'
  try {
    const url = new URL(to, window.location.origin)
    if (
      url.origin === window.location.origin &&
      !url.pathname.startsWith('//') &&
      !/^\/(?:login|register|forgot-password|restore|auth|api)(?:\/|$)/i.test(
        url.pathname,
      )
    ) {
      return url.pathname + url.search + url.hash
    }
  } catch {
    return '/'
  }
  return '/'
}
