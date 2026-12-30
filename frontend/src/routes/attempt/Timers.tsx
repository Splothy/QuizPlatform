import { useEffect, useState } from 'react'
import Icon from '../../shared/components/Icon'
import type { View } from './attemptApi'

import { display } from './display'

export default function Timers({
  view,
  offline,
}: {
  view: View
  offline: boolean
}) {
  const [now, setNow] = useState(Date.now)
  const accessDate =
    view.deadlineUtc &&
    !view.deadline &&
    Date.parse(view.deadlineUtc) - Date.parse(view.serverNow) > 3600000
  const timed = !!(
    (view.deadlineUtc && !accessDate) ||
    view.questionDeadlineUtc ||
    offline
  )
  useEffect(() => {
    if (!timed) return
    const interval = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(interval)
  }, [timed])
  function timer(title: string, date?: string | null) {
    if (!date) return null
    const time = Date.parse(date) - view.offset - now
    return (
      <span role="timer" className={time <= 10000 ? 'urgent' : ''}>
        <Icon name="timer" />
        {title} <b>{display(time)}</b>
      </span>
    )
  }
  return (
    <div className="attempt-timers">
      {timer('Питання', view.questionDeadlineUtc)}
      {accessDate && view.deadlineUtc ? (
        <span>
          Доступ до{' '}
          {new Date(view.deadlineUtc).toLocaleString('uk-UA', {
            dateStyle: 'short',
            timeStyle: 'short',
          })}
        </span>
      ) : (
        timer(view.deadline ? 'Тест' : 'Доступ', view.deadlineUtc)
      )}
      {offline && timer('Зв’язок', view.disconnectAt)}
    </div>
  )
}
