import { useEffect, useState } from 'react'

export function useCountdown(deadline: number, onTimeout: () => void) {
  const [seconds, setSeconds] = useState(() =>
    Math.max(0, Math.ceil((deadline - Date.now()) / 1000)),
  )

  useEffect(() => {
    const timer = window.setInterval(() => {
      const remaining = Math.max(0, Math.ceil((deadline - Date.now()) / 1000))
      setSeconds(remaining)
      if (remaining === 0) {
        window.clearInterval(timer)
        onTimeout()
      }
    }, 200)
    return () => window.clearInterval(timer)
  }, [deadline, onTimeout])

  return seconds
}
