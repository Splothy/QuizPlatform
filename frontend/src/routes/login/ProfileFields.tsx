import { useEffect } from 'react'
import { useFormContext, useWatch } from 'react-hook-form'
import { suggestNickname, type Profile } from './authApi'

export default function ProfileFields({
  suggest = true,
}: {
  suggest?: boolean
}) {
  const {
    register,
    control,
    setValue,
    getFieldState,
    formState: { errors },
  } = useFormContext<Profile>()
  const name = useWatch({ control, name: 'firstName' })?.trim()
  useEffect(() => {
    if (
      !suggest ||
      !name ||
      name.length > 100 ||
      getFieldState('nickname').isDirty
    )
      return
    const controller = new AbortController()
    const timer = setTimeout(async () => {
      try {
        const nickname = await suggestNickname(name, controller.signal)
        if (!controller.signal.aborted && !getFieldState('nickname').isDirty)
          setValue('nickname', nickname, { shouldValidate: true })
      } catch {
        /* Підказка необов’язкова, нік можна ввести вручну. */
      }
    }, 400)
    return () => {
      clearTimeout(timer)
      controller.abort()
    }
  }, [suggest, name, getFieldState, setValue])

  return (
    <>
      <div className="auth-pair">
        <label className="auth-field">
          Ім’я
          <input
            autoComplete="given-name"
            maxLength={100}
            required
            {...register('firstName')}
          />
          {errors.firstName && (
            <small role="alert">{errors.firstName.message}</small>
          )}
        </label>
        <label className="auth-field">
          Прізвище
          <input
            autoComplete="family-name"
            maxLength={100}
            required
            {...register('lastName')}
          />
          {errors.lastName && (
            <small role="alert">{errors.lastName.message}</small>
          )}
        </label>
      </div>
      <div className="auth-pair">
        <label className="auth-field">
          Нікнейм
          <input autoComplete="nickname" required {...register('nickname')} />
          {errors.nickname && (
            <small role="alert">{errors.nickname.message}</small>
          )}
        </label>
        <label className="auth-field">
          Тип профілю
          <select {...register('profileType')}>
            <option value="Personal">Особистий</option>
            <option value="Teacher">Учитель</option>
            <option value="Student">Студент</option>
          </select>
        </label>
      </div>
    </>
  )
}
