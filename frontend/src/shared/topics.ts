import type { IconName } from './components/Icon'

type Topic = { icon: IconName; cover: string }

const topics: Record<string, Topic> = {
  Веброзробка: { icon: 'code', cover: 'react' },
  Географія: { icon: 'globe', cover: 'globe' },
  Наука: { icon: 'flask', cover: 'space' },
  Історія: { icon: 'temple', cover: 'history' },
  Кіно: { icon: 'movie', cover: 'movies' },
  Спорт: { icon: 'trophy', cover: 'sport' },
}

export function getTopic(name: string): Topic {
  return Object.hasOwn(topics, name)
    ? topics[name]
    : { icon: 'grid', cover: 'default' }
}
