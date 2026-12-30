import { useState, type ReactNode } from 'react'

function Toggle({
  name,
  children,
  initial = false,
  change,
}: {
  name: string
  children: ReactNode
  initial?: boolean
  change?: (checked: boolean) => void
}) {
  return (
    <label className="toggle">
      <input
        name={name}
        type="checkbox"
        defaultChecked={initial}
        onChange={(e) => change?.(e.target.checked)}
      />
      {children}
    </label>
  )
}
function NumberField({
  name,
  label,
  min = 0,
  max = 2147483647,
  initial,
}: {
  name: string
  label: string
  min?: number
  max?: number
  initial?: number
}) {
  return (
    <label className="auth-field">
      {label}
      <input
        name={name}
        type="number"
        min={min}
        max={max}
        required={initial !== undefined}
        defaultValue={initial}
        placeholder="Як у квізі"
      />
    </label>
  )
}
function Shuffle({ name, label }: { name: string; label: string }) {
  return (
    <label className="auth-field">
      {label}
      <select name={name}>
        <option value="">Як у квізі</option>
        <option value="yes">Так</option>
        <option value="no">Ні</option>
      </select>
    </label>
  )
}

export default function RunSettings({ live }: { live: boolean }) {
  const [free, setFree] = useState(false)
  const [unlimited, setUnlimited] = useState(false)
  const [finish, setFinish] = useState(false)
  return (
    <>
      <Toggle name="guests" initial>
        Дозволити гостей
      </Toggle>
      {live ? (
        <>
          <Toggle name="lateJoin">Вхід після початку гри</Toggle>
          <Toggle name="individual">
            Показувати запитання на пристроях гравців
          </Toggle>
        </>
      ) : (
        <details>
          <summary>Спроби та доступ</summary>
          <div className="dialog-form">
            <Toggle name="unlimited" change={setUnlimited}>
              Необмежені спроби
            </Toggle>
            {!unlimited && (
              <NumberField
                name="limit"
                label="Спроб на учасника"
                initial={1}
                min={1}
              />
            )}
            <label className="auth-field">
              Закрити доступ
              <input type="datetime-local" name="closesAt" />
            </label>
            <p>За замовчуванням доступ діє 30 днів. Час місцевий.</p>
            <Toggle name="allowFinish" change={setFinish}>
              Дозволити завершити розпочаті спроби після закриття
            </Toggle>
            {finish && (
              <NumberField
                name="grace"
                label="Додатковий час без загального таймера, хв"
                min={1}
                max={525600}
                initial={60}
              />
            )}
          </div>
        </details>
      )}
      <details>
        <summary>Час і бали</summary>
        <div className="dialog-form">
          {!live && (
            <Toggle name="free" change={setFree}>
              Вільна навігація між запитаннями
            </Toggle>
          )}
          {free ? (
            <p>У цьому режимі немає окремих таймерів і бонусів за швидкість.</p>
          ) : (
            <>
              <Toggle name="game" initial={live}>
                Враховувати швидкість відповіді
              </Toggle>
              <NumberField name="seconds" label="На кожне запитання, с" />
            </>
          )}
          {!live && <NumberField name="totalSeconds" label="На весь квіз, с" />}
          <p>Порожнє поле зберігає налаштування квізу. Нуль вимикає таймер.</p>
        </div>
      </details>
      <details>
        <summary>Порядок запитань і відповідей</summary>
        <div className="dialog-form">
          <Shuffle name="shuffleQuestions" label="Перемішувати запитання" />
          <Shuffle name="shuffleAnswers" label="Перемішувати відповіді" />
        </div>
      </details>
      <details>
        <summary>Результати й рейтинг</summary>
        <div className="dialog-form">
          <label className="auth-field">
            Правильні відповіді
            <select name="reveal" defaultValue={live ? 'question' : 'finish'}>
              {!free && <option value="question">Після запитання</option>}
              <option value="finish">Після проходження</option>
              {!live && <option value="closed">Після закриття доступу</option>}
              <option value="never">Не показувати</option>
            </select>
          </label>
          <Toggle name="counts" initial>
            Кількість правильних відповідей
          </Toggle>
          <Toggle name="statistics">Загальна статистика</Toggle>
          <Toggle name="place" initial>
            Особисте місце
          </Toggle>
          <Toggle name="board" initial>
            Таблиця лідерів
          </Toggle>
          {live && (
            <Toggle name="topFive" initial>
              Показувати п’ятірку лідерів між запитаннями
            </Toggle>
          )}
        </div>
      </details>
    </>
  )
}
