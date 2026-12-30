import { useState } from 'react'
import {
  penalties,
  penaltySchema,
  type Question,
  type Rules,
} from './quizSchema'

type NumberProps = {
  label: string
  value: number
  onChange: (v: number) => void
  max?: number
  min?: number
}
function NumberField({
  label,
  value,
  onChange,
  max = 2147483647,
  min = 0,
}: NumberProps) {
  const [empty, setEmpty] = useState(false)
  return (
    <label className="auth-field">
      {label}
      <input
        type="number"
        min={min}
        max={max}
        value={empty ? '' : value}
        onBlur={() => setEmpty(false)}
        onChange={(e) => {
          setEmpty(!e.target.value)
          onChange(
            Math.max(
              min,
              Math.min(max, Math.trunc(e.target.valueAsNumber || 0)),
            ),
          )
        }}
      />
    </label>
  )
}
type Values = Pick<
  Rules,
  'points' | 'seconds' | 'partial' | 'penalty' | 'percent'
>
function Scoring({
  values,
  onChange,
  type,
}: {
  values: Values
  onChange: (p: Partial<Values>) => void
  type?: Question['type']
}) {
  const partial = !type || ['multiple', 'matching', 'order'].includes(type)
  return (
    <>
      <NumberField
        label="Час на запитання, с"
        value={values.seconds}
        onChange={(seconds) => onChange({ seconds })}
      />
      <small>0 — без таймера</small>
      {type !== 'poll' && (
        <NumberField
          label="Бали"
          value={values.points}
          min={1}
          max={1000000}
          onChange={(points) => onChange({ points })}
        />
      )}
      {partial && (
        <label className="toggle">
          <input
            type="checkbox"
            checked={values.partial}
            onChange={(e) => onChange({ partial: e.target.checked })}
          />
          Часткові бали
        </label>
      )}
      {partial && values.partial && (!type || type === 'multiple') && (
        <>
          <label className="auth-field">
            Штраф за помилку
            <select
              value={values.penalty}
              onChange={(e) =>
                onChange({ penalty: penaltySchema.parse(e.target.value) })
              }
            >
              {Object.entries(penalties).map(([key, label]) => (
                <option key={key} value={key}>
                  {label}
                </option>
              ))}
            </select>
          </label>
          {values.penalty === 'custom' && (
            <NumberField
              label="Відсоток від максимуму"
              max={100}
              value={values.percent}
              onChange={(percent) => onChange({ percent })}
            />
          )}
        </>
      )}
    </>
  )
}

export function DefaultsPanel({
  rules,
  change,
}: {
  rules: Rules
  change: (value: Rules) => void
}) {
  return (
    <aside className="editor-rules">
      <h2>Типові правила</h2>
      <Scoring values={rules} onChange={(p) => change({ ...rules, ...p })} />
      <NumberField
        label="Час на весь квіз, с"
        value={rules.totalSeconds}
        onChange={(totalSeconds) => change({ ...rules, totalSeconds })}
      />
      <label className="toggle">
        <input
          type="checkbox"
          checked={rules.shuffleQuestions}
          onChange={(e) =>
            change({ ...rules, shuffleQuestions: e.target.checked })
          }
        />
        Перемішати запитання
      </label>
      <label className="toggle">
        <input
          type="checkbox"
          checked={rules.shuffleAnswers}
          onChange={(e) =>
            change({ ...rules, shuffleAnswers: e.target.checked })
          }
        />
        Перемішати відповіді
      </label>
      <label className="toggle">
        <input
          type="checkbox"
          checked={rules.showAnswers}
          onChange={(e) => change({ ...rules, showAnswers: e.target.checked })}
        />
        Показати правильні відповіді
      </label>
    </aside>
  )
}
export function QuestionRules({
  q,
  rules,
  update,
  openDefaults,
}: {
  q: Question
  rules: Rules
  update: (p: Partial<Question>) => void
  openDefaults: () => void
}) {
  const inherited = [
    q.points,
    q.seconds,
    q.partial,
    q.penalty,
    q.percent,
  ].every((v) => v === null)
  const values = {
    points: q.points ?? rules.points,
    seconds: q.seconds ?? rules.seconds,
    partial: q.partial ?? rules.partial,
    penalty: q.penalty ?? rules.penalty,
    percent: q.percent ?? rules.percent,
  }
  return (
    <aside className="editor-rules">
      <h2>Налаштування</h2>
      <label className="toggle">
        <input
          type="checkbox"
          checked={inherited}
          onChange={(e) =>
            update(
              e.target.checked
                ? {
                    points: null,
                    seconds: null,
                    partial: null,
                    penalty: null,
                    percent: null,
                  }
                : values,
            )
          }
        />
        Як у квізі
      </label>
      {inherited ? (
        <>
          <div className="rule-summary">
            <span>
              <strong>
                {values.seconds ? values.seconds + ' с' : 'Без таймера'}
              </strong>
              Час на відповідь
            </span>
            <span>
              <strong>{q.type === 'poll' ? '—' : values.points}</strong>Бали
            </span>
          </div>
          <button className="auth-text" onClick={openDefaults}>
            Змінити правила квізу
          </button>
        </>
      ) : (
        <Scoring values={values} type={q.type} onChange={update} />
      )}
      {q.type === 'text' && (
        <label className="toggle">
          <input
            type="checkbox"
            checked={q.caseSensitive}
            onChange={(e) => update({ caseSensitive: e.target.checked })}
          />
          Враховувати регістр
        </label>
      )}
      {q.type === 'poll' && (
        <>
          <label className="toggle">
            <input
              type="checkbox"
              checked={q.anonymous}
              onChange={(e) => update({ anonymous: e.target.checked })}
            />
            Анонімні голоси
          </label>
          <label className="toggle">
            <input
              type="checkbox"
              checked={q.singleChoice}
              onChange={(e) => update({ singleChoice: e.target.checked })}
            />
            Лише один варіант
          </label>
          <p>Опитування не впливає на бали.</p>
        </>
      )}
    </aside>
  )
}
