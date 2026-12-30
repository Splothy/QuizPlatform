import type { Visibility } from './libraryApi'
export default function PublishFields({
  visibility,
  setVisibility,
  allowCopy,
}: {
  visibility: Visibility
  setVisibility: (v: Visibility) => void
  allowCopy: boolean
}) {
  return (
    <>
      <label className="auth-field">
        Доступ до квізу
        <select
          value={visibility}
          onChange={(e) =>
            setVisibility(
              e.target.value === 'public'
                ? 'public'
                : e.target.value === 'unlisted'
                  ? 'unlisted'
                  : 'private',
            )
          }
        >
          <option value="private">Приватний</option>
          <option value="unlisted">За посиланням</option>
          <option value="public">Публічний у каталозі</option>
        </select>
      </label>
      <p>
        {visibility === 'private'
          ? 'Лише ти бачиш квіз. Запрошення за кодом доступні й для приватної публікації.'
          : visibility === 'unlisted'
            ? 'Картку бачитиме кожен, хто має пряме посилання.'
            : 'Квіз побачать усі відвідувачі каталогу.'}
      </p>
      {visibility !== 'private' && (
        <label className="toggle">
          <input type="checkbox" name="copy" defaultChecked={allowCopy} />
          Дозволити копіювання з правильними відповідями
        </label>
      )}
      {visibility === 'public' && (
        <label>
          <input type="checkbox" name="confirm" required /> Підтверджую
          публікацію в каталозі
        </label>
      )}
    </>
  )
}
