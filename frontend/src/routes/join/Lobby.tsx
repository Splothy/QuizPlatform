import { useState } from 'react'
import Player from './Player'
import type { Room } from './liveApi'

export function Invitation({
  invite,
}: {
  invite: NonNullable<Room['invitation']>
}) {
  const [message, setMessage] = useState('')
  const link = window.location.origin + '/join#' + invite.key
  return (
    <div className="live-ticket">
      <div>
        <span>Код гри</span>
        <strong>
          {invite.code.slice(0, 3)} {invite.code.slice(3)}
        </strong>
      </div>
      <div>
        <b>{window.location.host}/join</b>
        <input
          aria-label="Посилання для гравців"
          readOnly
          value={link}
          onFocus={(e) => e.currentTarget.select()}
        />
        <button
          className="button secondary"
          onClick={async () => {
            try {
              await navigator.clipboard.writeText(link)
              setMessage('Посилання скопійовано.')
            } catch {
              setMessage('Виділи й скопіюй посилання вручну.')
            }
          }}
        >
          Скопіювати посилання
        </button>
        {message && <small role="status">{message}</small>}
      </div>
    </div>
  )
}

export default function Lobby({ room }: { room: Room }) {
  return (
    <>
      <h1>{room.title}</h1>
      {room.host && room.invitation ? (
        <Invitation key={room.invitation.key} invite={room.invitation} />
      ) : (
        <p className="live-wait">Ти у грі! Чекаємо на ведучого.</p>
      )}
      <h2 role="status">
        Гравців у лобі — {room.lobby?.length ?? 0}
        {room.capacity ? ' / ' + room.capacity : ''}
      </h2>
      <ul className="lobby-seats">
        {room.lobby?.map((s) => (
          <li key={s.id} className={room.seatId === s.id ? 'mine' : ''}>
            <Player cap={s.avatar.includes('cap')} />
            {s.name}
            {room.seatId === s.id && ' (ти)'}
          </li>
        ))}
      </ul>
      {room.host && !room.lobby?.length && (
        <p>Покажи код на спільному екрані або надішли посилання гравцям.</p>
      )}
    </>
  )
}
