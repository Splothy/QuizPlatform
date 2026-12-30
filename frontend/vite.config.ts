import { defineConfig } from 'vitest/config'
import { loadEnv } from 'vite'
import { spawnSync } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { mkdtempSync, readFileSync, rmdirSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import react from '@vitejs/plugin-react'
import vercel from './vercel.json' with { type: 'json' }

function developmentHttps() {
  const directory = mkdtempSync(join(tmpdir(), 'quiboo-https-'))
  const cert = join(directory, 'localhost.pem')
  const key = join(directory, 'localhost.key')
  const passphrase = randomBytes(32).toString('hex')
  try {
    // Той самий локальний сертифікат, який Kestrel вибирає в Development.
    const { status } = spawnSync(
      'dotnet',
      [
        'dev-certs',
        'https',
        '--export-path',
        cert,
        '--format',
        'PEM',
        '--password',
        passphrase,
      ],
      { windowsHide: true, stdio: 'ignore' },
    )
    if (status !== 0) {
      throw new Error(
        'Не вдалося завантажити сертифікат ASP.NET Core. Перевір dotnet dev-certs https --check.',
      )
    }
    return { cert: readFileSync(cert), key: readFileSync(key), passphrase }
  } finally {
    rmSync(key, { force: true })
    rmSync(cert, { force: true })
    rmdirSync(directory)
  }
}

export default defineConfig(({ mode, command }) => {
  const serve = command === 'serve' && mode !== 'test'
  const env = loadEnv(mode, process.cwd(), 'API_')
  // On Vercel the live socket must use the same backend as the HTTP proxy.
  const proxy = vercel.rewrites.find((rule) => rule.source === '/api/:path*')
  if (!proxy) throw new Error('У vercel.json відсутній маршрут /api/:path*.')
  const target =
    command === 'build' && (process.env.VERCEL || !env.API_ORIGIN)
      ? new URL(proxy.destination).origin
      : env.API_ORIGIN || 'https://localhost:7015'
  const api = new URL(target)
  if (api.protocol !== 'https:' || api.origin !== target)
    throw new Error('API_ORIGIN має бути HTTPS-адресою без шляху.')
  const https = serve ? developmentHttps() : undefined
  const upstream = {
    target,
    changeOrigin: true,
    secure: true,
    ca: api.hostname === 'localhost' ? https?.cert.toString('utf8') : undefined,
  }
  return {
    plugins: [react()],
    define: {
      __LIVE_ORIGIN__: JSON.stringify(api.origin),
      __WEB_ANALYTICS__:
        command === 'build' && process.env.VERCEL_ENV === 'production',
    },
    server: {
      https,
      proxy: {
        '^/api/category-writes(?:/|$)': {
          ...upstream,
          rewrite: (path) =>
            path.replace(/^\/api\/category-writes/, '/categories'),
        },
        '^/api(?:/|$)': upstream,
      },
    },
    test: {
      environment: 'jsdom',
      setupFiles: './tests/setup.ts',
    },
  }
})
