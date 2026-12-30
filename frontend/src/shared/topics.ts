import type { QuizListItem } from './types/quiz'

const covers = new Map([
  ['Веброзробка', 'react'],
  ['Технології', 'react'],
  ['Географія', 'globe'],
  ['Наука', 'space'],
  ['Космос', 'space'],
  ['Історія', 'history'],
  ['Кіно', 'movies'],
  ['Спорт', 'sport'],
])

export function quizCover(
  quiz: Pick<QuizListItem, 'id' | 'coverId'>,
  topics: string[],
) {
  if (quiz.coverId)
    return (
      '/api/quizzes/' +
      encodeURIComponent(quiz.id) +
      '/media/' +
      encodeURIComponent(quiz.coverId)
    )
  const cover = topics.includes('Історія')
    ? 'history'
    : topics.map((name) => covers.get(name)).find(Boolean)
  return cover ? '/covers/' + cover + '.jpg' : '/covers/default.svg'
}
