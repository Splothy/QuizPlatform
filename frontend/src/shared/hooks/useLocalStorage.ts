import { useEffect, useState } from 'react'

export function useLocalStorage(key: string) {
  const [value, setValue] = useState(() => {
    try {
      return localStorage.getItem(key) ?? ''
    } catch {
      return ''
    }
  })

  useEffect(() => {
    try {
      localStorage.setItem(key, value)
    } catch {
      // Коли сховище недоступне, фільтр залишається в пам’яті.
    }
  }, [key, value])

  return [value, setValue] as const
}
