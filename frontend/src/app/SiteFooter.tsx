import { Link } from 'react-router'
import Dialog from '../shared/components/Dialog'
import type { Consent } from './usePreferences'
import { brand } from '../shared/brand'

type Props = {
  open: boolean
  setOpen: (value: boolean) => void
  consent: Consent | null
  saveConsent: (choice: Consent) => void
  unavailable: boolean
}

export default function SiteFooter({
  consent,
  saveConsent,
  open,
  setOpen,
  unavailable,
}: Props) {
  function choose(choice: Consent) {
    saveConsent(choice)
    setOpen(false)
  }
  const choices = (
    <>
      <button
        type="button"
        onClick={() => choose({ functional: false, analytics: false })}
      >
        Тільки необхідні
      </button>
      <button
        type="button"
        onClick={() => choose({ functional: true, analytics: true })}
      >
        Прийняти всі
      </button>
    </>
  )
  return (
    <footer className="site-footer">
      <div className="container footer-row">
        <strong translate="no">{brand}</strong>
        {!consent && (
          <p>
            Для входу й гри потрібні cookie. З твого дозволу зберігаємо тему й
            гостьові закладки та рахуємо перегляди публічних сторінок через
            Vercel.
          </p>
        )}
        <div className="footer-actions">
          <button
            type="button"
            aria-haspopup="dialog"
            onClick={() => setOpen(true)}
          >
            {consent ? 'Налаштування cookie' : 'Налаштувати'}
          </button>
          {!consent && choices}
        </div>
        {unavailable && (
          <p role="status">
            Браузер не зберіг вибір. Аналітику зупинено для цієї вкладки.
          </p>
        )}
      </div>
      <nav aria-label="Правила Quiboo" className="container footer-policies">
        <Link to="/privacy">Політика конфіденційності</Link>
        <Link to="/cookies">Політика cookie</Link>
        <Link to="/terms">Умови використання</Link>
      </nav>
      {open && (
        <Dialog title="Налаштування cookie" onDismiss={() => setOpen(false)}>
          <form
            key={String(consent?.analytics) + String(consent?.functional)}
            className="dialog-form"
            onSubmit={(event) => {
              event.preventDefault()
              const fields = new FormData(event.currentTarget)
              choose({
                functional: fields.has('functional'),
                analytics: fields.has('analytics'),
              })
            }}
          >
            <p>
              Необхідні cookie підтримують сеанс, захищають запити та
              допомагають повернутися до гри. Вони завжди активні.
            </p>
            <label className="toggle">
              <input
                type="checkbox"
                role="switch"
                name="functional"
                defaultChecked={consent?.functional}
              />{' '}
              Запам’ятовувати тему й гостьові закладки на цьому пристрої
            </label>
            <label className="toggle">
              <input
                type="checkbox"
                role="switch"
                name="analytics"
                defaultChecked={consent?.analytics}
              />{' '}
              Дозволити аналітику відвідувань через Vercel
            </label>
            <Link
              className="auth-text"
              to="/cookies"
              onClick={() => setOpen(false)}
            >
              Як працюють cookie й аналітика
            </Link>
            <button className="button primary" type="submit">
              Зберегти вибір
            </button>
            <div className="footer-actions">{choices}</div>
          </form>
        </Dialog>
      )}
    </footer>
  )
}
