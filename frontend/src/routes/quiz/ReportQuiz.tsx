import { useMutation } from '@tanstack/react-query'
import { useForm, useWatch } from 'react-hook-form'
import { report } from '../../shared/api/publicationApi'
import { HttpError } from '../../shared/api/httpClient'
import Dialog from '../../shared/components/Dialog'

const reasons = {
  errors: 'Помилки у квізі',
  abuse: 'Образливий вміст',
  spam: 'Спам',
  copyright: 'Порушення авторських прав',
  fraud: 'Шахрайство',
  images: 'Недоречні зображення',
  other: 'Інше',
}

export default function ReportQuiz({
  id,
  close,
}: {
  id: string
  close: () => void
}) {
  const {
    register,
    handleSubmit,
    control,
    formState: { errors },
  } = useForm<{ reason: string; comment: string }>()
  const other = useWatch({ control, name: 'reason' }) === 'other'
  const send = useMutation({
    mutationFn: ({ reason, comment }: { reason: string; comment: string }) =>
      report(id, reason, comment),
    gcTime: 0,
  })
  const duplicate = send.error instanceof HttpError && send.error.status === 409
  return (
    <Dialog title="Скарга на квіз" onDismiss={close}>
      {send.isSuccess || duplicate ? (
        <div className="dialog-form">
          <p role="status">
            {duplicate
              ? 'Твоя скарга на цей квіз уже на розгляді.'
              : 'Скаргу надіслано. Рішення з’явиться у сповіщеннях.'}
          </p>
          <button className="button primary" onClick={close}>
            Готово
          </button>
        </div>
      ) : (
        <form
          className="dialog-form report-form"
          onSubmit={handleSubmit((values) => send.mutate(values))}
        >
          <label>
            Причина
            <select required {...register('reason')}>
              <option value="">Обери причину</option>
              {Object.entries(reasons).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </label>
          <label>
            Коментар{!other && ' (необов’язково)'}
            <textarea
              rows={4}
              maxLength={1000}
              {...register('comment', {
                validate: (value) =>
                  !other || !!value.trim() || 'Додай коротке пояснення.',
              })}
            />
          </label>
          {other && errors.comment && (
            <p role="alert">{errors.comment.message}</p>
          )}
          {send.error && (
            <p role="alert">
              {send.error instanceof HttpError
                ? send.error.message
                : 'Не вдалося надіслати скаргу.'}
            </p>
          )}
          <button className="button primary" disabled={send.isPending}>
            {send.isPending ? 'Надсилання…' : 'Надіслати скаргу'}
          </button>
        </form>
      )}
    </Dialog>
  )
}
