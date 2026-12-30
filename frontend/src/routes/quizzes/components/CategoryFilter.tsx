import { useState } from 'react'
import Dialog from '../../../shared/components/Dialog'
import Icon from '../../../shared/components/Icon'
import type { Category } from '../../../shared/types/quiz'
import type { Filters } from '../useCatalog'

type Props = {
  categories: Category[]
  value: Filters
  onChange: (next: Filters) => void
}

export default function CategoryFilter({ categories, value, onChange }: Props) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <button
        className="category-filter"
        type="button"
        aria-haspopup="dialog"
        onClick={() => setOpen(true)}
      >
        <Icon name="filters" />
        Фільтри
      </button>
      {open && (
        <Dialog title="Фільтри" onDismiss={() => setOpen(false)}>
          <FilterForm
            categories={categories}
            value={value}
            onChange={(next) => {
              setOpen(false)
              onChange(next)
            }}
          />
        </Dialog>
      )}
    </>
  )
}

function FilterForm({ categories, value, onChange }: Props) {
  const [untimed, setUntimed] = useState(value.untimed)
  const [error, setError] = useState(false)
  return (
    <form
      className="dialog-form catalog-filters"
      onChange={() => setError(false)}
      onSubmit={(event) => {
        event.preventDefault()
        const data = new FormData(event.currentTarget)
        const min = Number(data.get('min')) || null
        const max = Number(data.get('max')) || null
        if (min && max && min > max) {
          setError(true)
          return
        }
        onChange({
          ids: data.getAll('category').map(String),
          min,
          max,
          untimed,
        })
      }}
    >
      <fieldset>
        <legend>Будь-яка з тем</legend>
        <div className="filter-topics">
          {categories.map((c) => (
            <label key={c.id}>
              <input
                type="checkbox"
                name="category"
                value={c.id}
                defaultChecked={value.ids.includes(c.id)}
              />
              {c.name}
            </label>
          ))}
        </div>
      </fieldset>
      <fieldset>
        <legend>Тривалість у хвилинах</legend>
        <div className="duration-range">
          <label>
            Від
            <input
              type="number"
              inputMode="numeric"
              min={1}
              max={2147483647}
              name="min"
              defaultValue={value.min ?? ''}
              disabled={untimed}
            />
          </label>
          <label>
            До
            <input
              type="number"
              inputMode="numeric"
              min={1}
              max={2147483647}
              name="max"
              defaultValue={value.max ?? ''}
              disabled={untimed}
            />
          </label>
        </div>
        {error && (
          <p role="alert">Мінімальна тривалість перевищує максимальну.</p>
        )}
        <label>
          <input
            type="checkbox"
            checked={untimed}
            onChange={(e) => setUntimed(e.target.checked)}
          />
          Лише без таймера
        </label>
      </fieldset>
      <div className="footer-actions">
        <button
          type="button"
          onClick={() =>
            onChange({ ids: [], min: null, max: null, untimed: false })
          }
        >
          Скинути
        </button>
        <button type="submit" className="button primary">
          Застосувати
        </button>
      </div>
    </form>
  )
}
