import { pageTitle } from '../../shared/brand'
import { useAccount } from './useAccount'
export default function PreferencesPage() {
  const { theme, toggleTheme, consent, openSettings } = useAccount()
  return (
    <>
      <title>{pageTitle('Налаштування')}</title>
      <h1>Налаштування</h1>
      <div className="setting">
        <div>
          <strong>Оформлення</strong>
          <p>
            {consent?.functional
              ? 'Тема зберігається на цьому пристрої.'
              : 'Тема діє до оновлення сторінки.'}
          </p>
        </div>
        <label className="toggle">
          <input
            type="checkbox"
            role="switch"
            checked={theme === 'dark'}
            onChange={toggleTheme}
          />
          Темна тема
        </label>
      </div>
      <div className="setting">
        <div>
          <strong>Конфіденційність</strong>
          <p>
            Збереження налаштувань{' '}
            {consent?.functional ? 'дозволено' : 'вимкнено'}. Аналітика{' '}
            {consent?.analytics ? 'дозволена' : 'вимкнена'}.
          </p>
        </div>
        <button
          type="button"
          className="button secondary"
          aria-haspopup="dialog"
          onClick={openSettings}
        >
          Керувати cookie
        </button>
      </div>
    </>
  )
}
