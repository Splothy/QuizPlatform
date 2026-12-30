import type { FormEvent } from 'react'

export function fieldsOf(event: FormEvent<HTMLFormElement>) {
  event.preventDefault()
  const fields = new FormData(event.currentTarget)
  return (key: string) => String(fields.get(key) ?? '')
}
