import { fieldsOf } from './fieldsOf'
import { lazy, Suspense, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { brand } from '../../shared/brand'
import { verifyFactor, sessionQuery } from '../../shared/api/accountApi'
import AuthFrame from './AuthFrame'
import { CodeField, FactorFields, Submit } from './Fields'
import { enableFactor, setupFactor } from './authApi'
import type { useSignIn } from './useSignIn'
import { useTask } from './useTask'

const QRCode = lazy(async () => ({
  default: (await import('qrcode.react')).QRCodeSVG,
}))

export function SetupFactor({
  onDone,
  onCancel,
}: {
  onDone: () => Promise<void>
  onCancel: () => Promise<void>
}) {
  const [setup, setSetup] = useState<Awaited<ReturnType<typeof setupFactor>>>()
  const [codes, setCodes] = useState<string[]>()
  const client = useQueryClient()
  const task = useTask()
  if (codes)
    return (
      <AuthFrame title="Резервні коди">
        <p>
          Збережи їх у надійному місці. Кожен код діє один раз. Без застосунку
          та цих кодів ти втратиш доступ до акаунта.
        </p>
        <ul className="recovery-list">
          {codes.map((code) => (
            <li key={code}>
              <code>{code}</code>
            </li>
          ))}
        </ul>
        <form
          onSubmit={(event) => {
            event.preventDefault()
            void task.run(onDone)
          }}
        >
          <fieldset disabled={task.pending}>
            <label className="factor-switch">
              <input type="checkbox" required />Я зберіг усі коди
            </label>
            <Submit {...task} label="Продовжити" />
          </fieldset>
        </form>
      </AuthFrame>
    )
  return (
    <AuthFrame title="Налаштування 2FA">
      {setup ? (
        <>
          <p>
            Відскануй QR-код у застосунку Authenticator або введи цей ключ
            вручну.
          </p>
          <div className="auth-qr">
            <Suspense fallback={null}>
              <QRCode
                value={setup.uri}
                marginSize={4}
                size={176}
                title="Код для налаштування Authenticator"
              />
            </Suspense>
            <code>{setup.key}</code>
          </div>
        </>
      ) : (
        <p>
          Додай {brand} до застосунку Authenticator. Після налаштування під час
          входу знадобиться одноразовий код.
        </p>
      )}
      <form
        key={setup ? 'enable' : 'start'}
        onSubmit={(event) => {
          const field = fieldsOf(event)
          void task.run(
            async () => {
              if (!setup) {
                setSetup(await setupFactor())
                return
              }
              const values = await enableFactor(field('code'))
              setSetup(undefined)
              setCodes(values)
              void client.invalidateQueries({ queryKey: sessionQuery.queryKey })
            },
            {
              401: 'Перевір код. Якщо минуло п’ять хвилин, увійди ще раз.',
              409: 'Перевір, чи 2FA вже ввімкнено.',
            },
          )
        }}
      >
        <fieldset disabled={task.pending}>
          {setup && <CodeField label="Код Authenticator" />}
          <Submit
            {...task}
            label={setup ? 'Увімкнути 2FA' : 'Отримати QR-код'}
          />
          <button
            type="button"
            className="auth-text"
            onClick={() => void task.run(onCancel)}
          >
            Скасувати
          </button>
        </fieldset>
      </form>
    </AuthFrame>
  )
}

export default function FactorStep({
  flow,
}: {
  flow: ReturnType<typeof useSignIn>
}) {
  const task = useTask()
  if (flow.step === 'setup')
    return (
      <SetupFactor
        onDone={() => flow.finish('authenticated')}
        onCancel={flow.cancel}
      />
    )
  return (
    <AuthFrame title="Підтверди вхід">
      <p>
        Введи код із застосунку Authenticator. Якщо ти втратив доступ до нього,
        скористайся резервним кодом.
      </p>
      <form
        onSubmit={(event) => {
          const field = fieldsOf(event)
          void task.run(
            async () =>
              flow.finish(
                await verifyFactor(field('code').trim(), !!field('recovery')),
              ),
            {
              401: 'Код недійсний або час входу минув. Перевір код чи увійди ще раз.',
            },
          )
        }}
      >
        <fieldset disabled={task.pending}>
          <FactorFields />
          <Submit {...task} label="Увійти" />
          <button
            type="button"
            className="auth-text"
            onClick={() => void task.run(flow.cancel)}
          >
            Скасувати вхід
          </button>
        </fieldset>
      </form>
    </AuthFrame>
  )
}
