const format = new Intl.NumberFormat('uk-UA', { maximumFractionDigits: 2 })
export function bytes(value: number) {
  return value >= 1048576
    ? format.format(value / 1048576) + ' МіБ'
    : value >= 1024
      ? format.format(value / 1024) + ' КіБ'
      : value + ' Б'
}
export function deadline(start: string) {
  return new Date(Date.parse(start) + 86400000).toLocaleString('uk-UA', {
    dateStyle: 'short',
    timeStyle: 'short',
  })
}
