export function invitation(value: string) {
  const text = value.trim()
  const prefix = window.location.origin + '/join#'
  const token = text.startsWith(prefix) ? text.slice(prefix.length) : text
  if (/^\d{3}\s?\d{3}$/.test(token)) return { code: token.replace(/\s/, '') }
  if (/^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i.test(token))
    return { key: token }
  return null
}

export const invalidInvite =
  'Введи шість цифр або повне посилання на гру Quiboo.'
