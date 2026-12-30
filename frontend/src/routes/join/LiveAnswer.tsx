import { useEffect, useRef, useState } from 'react'
import AnswerFields from '../attempt/AnswerFields'
import { answerWriter, initialDraft } from './answerWriter'
import type { Room } from './liveApi'
import Player from './Player'

export default function LiveAnswer({
  room,
  active,
  sync,
}: {
  room: Room
  active: boolean
  sync: () => void
}) {
  const [start] = useState(room)
  const [draft, setDraft] = useState(() => initialDraft(room))
  const writer = useRef<ReturnType<typeof answerWriter> | null>(null)
  useEffect(() => {
    const instance = answerWriter(start, setDraft, sync)
    writer.current = instance
    return () => {
      instance.dispose()
      writer.current = null
    }
  }, [start, sync])
  useEffect(() => {
    writer.current?.observe(room, active)
  }, [room, active])
  const q = room.question
  if (!q) return null
  if (draft.status === 'confirmed')
    return (
      <div className="live-wait" role="status">
        <Player />
        <h1>{q.type === 'poll' ? 'Голос зараховано' : 'Відповідь прийнято'}</h1>
        <p>Чекаємо на завершення запитання.</p>
      </div>
    )
  const shared = !room.individual && !q.text && !q.image
  return (
    <div className="attempt">
      <fieldset className="attempt-prompt" disabled={!active || draft.locked}>
        <AnswerFields
          auth={room.runId}
          free={false}
          value={draft.value}
          question={{
            ...q,
            revision: room.saved?.revision ?? 0,
            points: 0,
            answered: false,
            confirmed: false,
            text: shared ? 'Дивись на екран ведучого' : q.text,
          }}
          edit={(answer, confirm) => writer.current?.edit(answer, confirm)}
        />
      </fieldset>
      <p role="status">
        {draft.status === 'sending'
          ? 'Зберігаємо відповідь…'
          : draft.status === 'saved'
            ? 'Чернетку збережено. Підтвердь відповідь.'
            : draft.status === 'error'
              ? 'Відповідь не прийнята. Перевір вибір і спробуй ще раз.'
              : draft.status === 'retry'
                ? 'Звіряємо відповідь із сервером…'
                : ''}
      </p>
    </div>
  )
}
