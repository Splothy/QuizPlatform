import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterAll, afterEach, beforeAll, beforeEach, vi } from 'vitest'
import { server } from './api'
import { resetCsrf } from '../src/shared/api/httpClient'

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
beforeEach(() => localStorage.clear())
afterEach(() => {
  cleanup()
  server.resetHandlers()
  resetCsrf()
  vi.useRealTimers()
})
afterAll(() => server.close())

// У jsdom ще немає modal API. Нативний фокус і Escape перевіряємо у браузері.
const dialog = HTMLDialogElement.prototype
const needsDialog = typeof dialog.showModal !== 'function'
beforeAll(() => {
  if (needsDialog) {
    dialog.showModal = function () {
      this.open = true
    }
    dialog.close = function () {
      this.open = false
    }
  }
})
afterAll(() => {
  if (needsDialog) {
    Reflect.deleteProperty(dialog, 'showModal')
    Reflect.deleteProperty(dialog, 'close')
  }
})
