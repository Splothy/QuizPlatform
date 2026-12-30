type Props = {
  page: number
  pages: number
  onChange: (page: number) => void
  label?: string
}

export default function Pagination({
  page,
  pages,
  onChange,
  label = 'Сторінки каталогу',
}: Props) {
  if (pages <= 1 && page === 1) return null
  return (
    <nav className="pagination" aria-label={label}>
      <button
        type="button"
        className="button secondary"
        disabled={page <= 1}
        onClick={() => onChange(page - 1)}
      >
        Назад
      </button>
      <span role="status">
        {page} з {Math.max(pages, page)}
      </span>
      <button
        type="button"
        className="button secondary"
        disabled={page >= pages}
        onClick={() => onChange(page + 1)}
      >
        Далі
      </button>
    </nav>
  )
}
