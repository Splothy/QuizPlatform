import { useState } from 'react'
import { invitation, invalidInvite } from '../../join/invite'
import { Link, useNavigate } from 'react-router'
import { brand } from '../../../shared/brand'
import Dialog from '../../../shared/components/Dialog'
import Icon from '../../../shared/components/Icon'

export default function Hero() {
  const navigate = useNavigate()
  const [joining, setJoining] = useState(false)
  return (
    <>
      <section className="hero" aria-labelledby="hero-title">
        <div className="container intro">
          <div>
            <h1 id="hero-title">
              Хто швидше
              <br /> відповість?
            </h1>
            <p>
              <span translate="no">{brand}</span> — онлайн-квізи для компанії.
              Вибери тему й запроси друзів за кодом або приєднайся до їхньої
              гри.
            </p>
            <div className="hero-actions">
              <button
                className="button primary"
                type="button"
                aria-haspopup="dialog"
                onClick={() => setJoining(true)}
              >
                Приєднатись до гри
              </button>
              <Link className="button secondary" to="/quizzes/new">
                <Icon name="plus" />
                Створити гру
              </Link>
            </div>
          </div>
          <img
            className="duel"
            src="/duel.svg"
            width="640"
            height="428"
            fetchPriority="high"
            alt=""
          />
        </div>
      </section>
      {joining && (
        <Dialog title="Приєднатись до гри" onDismiss={() => setJoining(false)}>
          <div className="dialog-form">
            <form
              className="dialog-form"
              onSubmit={(e) => {
                e.preventDefault()
                const value = invitation(
                  String(new FormData(e.currentTarget).get('invite')),
                )
                if (value) {
                  setJoining(false)
                  void navigate('/join#' + (value.code ?? value.key))
                }
              }}
            >
              <label className="auth-field">
                Код або посилання
                <input
                  name="invite"
                  required
                  placeholder="002 031"
                  autoComplete="off"
                  onChange={(e) =>
                    e.target.setCustomValidity(
                      invitation(e.target.value) ? '' : invalidInvite,
                    )
                  }
                />
              </label>
              <button className="button primary">Далі</button>
            </form>
            <Link
              className="button secondary"
              to="/#catalog"
              onClick={() => setJoining(false)}
            >
              Переглянути каталог
            </Link>
          </div>
        </Dialog>
      )}
    </>
  )
}
