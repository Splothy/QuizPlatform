export function display(ms: number) {
  const seconds = Math.max(0, Math.ceil(ms / 1000))
  const part = (n: number) => String(n).padStart(2, '0')
  return (
    (seconds >= 3600 ? Math.floor(seconds / 3600) + ':' : '') +
    part(Math.floor(seconds / 60) % 60) +
    ':' +
    part(seconds % 60)
  )
}
