// Vercel проксіює HTTP. Для прямого SignalR Vite передає клієнту лише публічний origin.
const target =
  process.env.API_ORIGIN || process.env.VITE_API_URL?.replace(/\/$/, '')
const origin = new URL(target ?? '')
if (origin.protocol !== 'https:' || origin.origin !== target) {
  throw new Error(
    'API_ORIGIN має бути HTTPS-адресою API без шляху та кінцевого /.',
  )
}

export const config = {
  rewrites: [
    {
      source: '/api/category-writes/:path*',
      destination: origin.origin + '/categories/:path*',
    },
    { source: '/api/:path*', destination: origin.origin + '/api/:path*' },
    { source: '/(.*)', destination: '/index.html' },
  ],
}
