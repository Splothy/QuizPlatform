import { useState } from 'react'
import { Action, Data } from './Shared'
import { useAdminQuery, field } from './adminApi'
import { settings, labels, limitKeys, limitsFrom } from './limits'
const parameters = [
  ['concurrentGames', 'Одночасні ігри', 2147483647],
  ['invitationDays', 'Доступ за запрошенням, днів', 36500],
  ['detailRetentionDays', 'Детальна статистика, днів', 36500],
  ['loginAttempts', 'Спроб входу до блокування', 20],
  ['lockoutMinutes', 'Тривалість блокування, хв', 1440],
] as const
export default function Settings() {
  const query = useAdminQuery('settings', settings)
  const [open, setOpen] = useState(false)
  return (
    <Data query={query}>
      {(s) => (
        <>
          <p>
            Реєстрація {s.registrationEnabled ? 'відкрита' : 'закрита'} · Режим
            обслуговування {s.maintenance ? 'увімкнено' : 'вимкнено'}
          </p>
          <button className="button primary" onClick={() => setOpen(true)}>
            Змінити налаштування
          </button>
          <h2>Ліміти</h2>
          <table>
            <thead>
              <tr>
                <th>Параметр</th>
                <th>Загальний</th>
                <th>Межа для Admin</th>
              </tr>
            </thead>
            <tbody>
              {limitKeys.map((k) => (
                <tr key={k}>
                  <th scope="row">{labels[k]}</th>
                  <td>{s.defaults[k]}</td>
                  <td>{s.adminMaximum[k]}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <h2>Ігри, зберігання та безпека</h2>
          <dl>
            {parameters.map(([k, label]) => (
              <div key={k}>
                <dt>{label}</dt>
                <dd>{s[k]}</dd>
              </div>
            ))}
          </dl>
          {open && (
            <Action
              title="Налаштування платформи"
              submit="Застосувати до платформи"
              close={() => setOpen(false)}
              build={(form) => ({
                method: 'PUT',
                path: '/admin/settings',
                data: {
                  defaults: limitsFrom(form, 'defaults'),
                  adminMaximum: limitsFrom(form, 'adminMaximum'),
                  ...Object.fromEntries(
                    parameters.map(([key]) => [key, Number(field(form, key))]),
                  ),
                  registrationEnabled: form.has('registrationEnabled'),
                  maintenance: form.has('maintenance'),
                },
              })}
            >
              <label>
                <input
                  type="checkbox"
                  name="registrationEnabled"
                  defaultChecked={s.registrationEnabled}
                />{' '}
                Дозволити реєстрацію
              </label>
              <label>
                <input
                  type="checkbox"
                  name="maintenance"
                  defaultChecked={s.maintenance}
                />{' '}
                Режим обслуговування
              </label>
              <p>
                Режим обслуговування обмежує доступ користувачів до платформи.
              </p>
              {(['defaults', 'adminMaximum'] as const).map((group) => (
                <fieldset key={group}>
                  <legend>
                    {group === 'defaults'
                      ? 'Загальні ліміти'
                      : 'Максимум для винятків Admin'}
                  </legend>
                  {limitKeys.map((k) => (
                    <label key={k}>
                      {labels[k]}
                      <input
                        name={group + k}
                        defaultValue={s[group][k]}
                        type="number"
                        min="1"
                        max="2147483647"
                        required
                      />
                    </label>
                  ))}
                </fieldset>
              ))}
              {parameters.map(([k, label, max]) => (
                <label key={k}>
                  {label}
                  <input
                    type="number"
                    name={k}
                    required
                    defaultValue={s[k]}
                    min="1"
                    max={max}
                  />
                </label>
              ))}
            </Action>
          )}
        </>
      )}
    </Data>
  )
}
