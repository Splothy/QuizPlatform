import type { Room } from './liveApi'

export default function HostQuestion({ room }: { room: Room }) {
  const { question: q, distribution: dist } = room
  if (!q) return null
  const media = '/api/runs/' + room.runId + '/live/media/'
  const key = dist?.key
  const votes = new Map(dist?.counts?.map((x) => [x.id, x.votes]))
  const label = (id: string) => {
    const i = q.options.findIndex((x) => x.id === id)
    const o = q.options[i]
    return o?.text || o?.image?.alt || 'АБВГДЕ'[i]
  }
  const summary = dist?.summary
  return (
    <section className="live-prompt">
      <h1>
        {q.text ||
          (q.type === 'poll' ? 'Опитування' : 'Запитання із зображенням')}
      </h1>
      {q.image && (
        <img
          className="live-picture"
          src={media + q.image.assetId}
          alt={q.image.alt ?? ''}
        />
      )}
      {q.type === 'text' && (
        <p>
          {dist
            ? key?.accepted?.join(' / ')
            : 'Введіть відповідь на своєму пристрої'}
        </p>
      )}
      {q.type === 'order' && !dist && (
        <p>Розташуйте варіанти у правильному порядку</p>
      )}
      {q.type === 'matching' && !dist && (
        <p>Знайдіть пари на своєму пристрої</p>
      )}
      <div className="live-options">
        {q.options.map((o, i) => {
          const correct = key?.correct?.includes(o.id)
          return (
            <div
              key={o.id}
              className={
                'live-option' +
                (correct ? ' right' : correct === false ? ' dim' : '')
              }
            >
              <span className="choice-mark">{'АБВГДЕ'[i]}</span>
              <div>
                {o.image && (
                  <img src={media + o.image.assetId} alt={o.image.alt ?? ''} />
                )}
                {o.text}
              </div>
              {correct && <strong aria-label="Правильний варіант">✓</strong>}
              {votes.has(o.id) && (
                <b aria-label={'Голосів ' + votes.get(o.id)}>
                  {votes.get(o.id)}
                </b>
              )}
            </div>
          )
        })}
      </div>
      {key?.order && (
        <p>Правильний порядок — {key.order.map(label).join(' → ')}</p>
      )}
      {key?.pairs?.map((pair) => (
        <p key={pair.id}>
          {label(pair.id)} — {pair.match}
        </p>
      ))}
      {q.anonymous && dist && !dist.counts && (
        <p>
          Учасників опитування — {dist.total}. Розподіл приховано до п’яти
          голосів.
        </p>
      )}
      {summary && (
        <p>
          Правильних {summary.correct} · Частково правильних {summary.partial} ·
          Неправильних {summary.incorrect}
        </p>
      )}
    </section>
  )
}
