import { useOutletContext } from 'react-router'
import { useEffect, useState } from 'react'
import { z } from 'zod'

const consentKey = 'preferences.consent'
const themeKey = 'preferences.theme'
const bookmarksKey = 'quizzes.bookmarks'
const bookmarkList = z.array(z.guid()).max(100)

function readBookmarks() {
  try {
    return bookmarkList.parse(
      JSON.parse(localStorage.getItem(bookmarksKey) ?? '[]'),
    )
  } catch {
    return []
  }
}
export const policyVersion = 2
const policy = z.object({
  version: z.literal(policyVersion),
  functional: z.boolean(),
  analytics: z.boolean(),
})
export type Consent = Pick<z.infer<typeof policy>, 'functional' | 'analytics'>

function storedChoice() {
  try {
    const raw = localStorage.getItem(consentKey)
    if (!raw) return null
    return JSON.parse(raw) as unknown
  } catch {
    return null
  }
}

export function readConsent() {
  return policy.safeParse(storedChoice()).data ?? null
}

function clearOptional() {
  localStorage.removeItem(themeKey)
  localStorage.removeItem(bookmarksKey)
}

function readTheme() {
  try {
    return localStorage.getItem(themeKey) === 'dark' ? 'dark' : 'light'
  } catch {
    return 'light'
  }
}

export function usePreferences() {
  const [consent, setConsent] = useState(readConsent)
  const [theme, setTheme] = useState(() =>
    consent?.functional ? readTheme() : 'light',
  )
  const [unavailable, setUnavailable] = useState(false)
  const [bookmarks, setBookmarks] = useState(() =>
    consent?.functional ? readBookmarks() : [],
  )

  useEffect(() => {
    // Старий каталог записував фільтри без вибору користувача.
    try {
      localStorage.removeItem('quizzes.search')
      localStorage.removeItem('quizzes.category')
      // Зберігаємо раніше дозволені закладки до нового вибору, але не використовуємо їх.
      const previous = policy
        .extend({ version: z.literal(1) })
        .safeParse(storedChoice())
      if (!readConsent()?.functional && !previous.data?.functional) {
        clearOptional()
      }
    } catch {
      // Без доступу до сховища налаштування діють у цій вкладці.
    }
    function sync(event: StorageEvent) {
      if (
        event.key !== null &&
        event.key !== consentKey &&
        event.key !== themeKey &&
        event.key !== bookmarksKey
      )
        return
      const choice = readConsent()
      setConsent(choice)
      if (!choice?.functional) {
        try {
          clearOptional()
        } catch {
          setUnavailable(true)
        }
      }
      setBookmarks(choice?.functional ? readBookmarks() : [])
      if (choice?.functional) setTheme(readTheme())
    }
    window.addEventListener('storage', sync)
    return () => window.removeEventListener('storage', sync)
  }, [])

  function toggleTheme() {
    const next = theme === 'light' ? 'dark' : 'light'
    setTheme(next)
    if (!consent?.functional || !readConsent()?.functional) return
    try {
      localStorage.setItem(themeKey, next)
    } catch {
      setUnavailable(true)
    }
  }

  function saveConsent(choice: Consent) {
    const value = { ...choice, version: policyVersion } as const
    setConsent(value)
    setBookmarks(choice.functional ? readBookmarks() : [])
    try {
      if (!choice.functional) clearOptional()
      localStorage.setItem(consentKey, JSON.stringify(value))
      if (choice.functional) localStorage.setItem(themeKey, theme)
      setUnavailable(false)
    } catch {
      setUnavailable(true)
      // Якщо запис заблокований або немає місця, попередня згода не має відновитися.
      try {
        localStorage.removeItem(consentKey)
        clearOptional()
      } catch {
        // У приватному режимі браузер може заборонити й видалення.
      }
    }
  }
  function toggleBookmark(id: string) {
    if (!readConsent()?.functional)
      throw new Error(
        'Дозволь збереження гостьових закладок у налаштуваннях cookie.',
      )
    const ids = readBookmarks()
    const next = ids.includes(id)
      ? ids.filter((item) => item !== id)
      : [...ids, id]
    if (next.length > 100)
      throw new Error(
        'На пристрої вже є 100 закладок. Видали одну, щоб додати нову.',
      )
    try {
      localStorage.setItem(bookmarksKey, JSON.stringify(next))
      setBookmarks(next)
    } catch {
      throw new Error('Браузер не дозволив записати закладку.')
    }
  }
  return {
    theme,
    toggleTheme,
    consent,
    saveConsent,
    unavailable,
    bookmarks,
    toggleBookmark,
  }
}
export type Preferences = Pick<
  ReturnType<typeof usePreferences>,
  | 'bookmarks'
  | 'toggleBookmark'
  | 'consent'
  | 'saveConsent'
  | 'theme'
  | 'toggleTheme'
> & { openSettings: () => void }
export function useGuestPreferences() {
  return useOutletContext<Preferences>()
}
