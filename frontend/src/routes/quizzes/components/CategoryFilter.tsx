import type { Category } from '../../../shared/types/quiz'
import Icon from '../../../shared/components/Icon'
import { getTopic } from '../../../shared/topics'

type Props = {
  categories: Category[]
  value: string
  onChange: (categoryId: string) => void
}

export default function CategoryFilter({ categories, value, onChange }: Props) {
  return (
    <div className="categories" role="group" aria-label="Фільтр за категорією">
      <button
        type="button"
        aria-pressed={value === ''}
        onClick={() => onChange('')}
      >
        <Icon name="grid" />
        Усі
      </button>
      {categories.map((category) => (
        <button
          key={category.id}
          type="button"
          aria-pressed={value === category.id}
          onClick={() => onChange(category.id)}
        >
          <Icon name={getTopic(category.name).icon} />
          {category.name}
        </button>
      ))}
    </div>
  )
}
