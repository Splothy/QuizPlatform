import { useEffect, useState } from 'react'

export default function ResendButton({
  onClick,
  label = 'Надіслати код ще раз',
}: {
  onClick: () => void
  label?: string
}) {
  const [until] = useState(() => Date.now() + 60000)
  const [seconds, setSeconds] = useState(60)
  useEffect(() => {
    const timer = setInterval(() => {
      const left = Math.max(0, Math.ceil((until - Date.now()) / 1000))
      setSeconds(left)
      if (!left) clearInterval(timer)
    }, 1000)
    return () => clearInterval(timer)
  }, [until])
  return (
    <button
      type="button"
      className="auth-text"
      disabled={seconds > 0}
      onClick={onClick}
    >
      {label}
      {seconds > 0 ? ' через ' + seconds + ' с' : ''}
    </button>
  )
}
