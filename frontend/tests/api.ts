import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { QuizListItem, QuizDetails } from '../src/shared/types/quiz'

const createdAt = '2026-12-17T10:00:00Z'
const web = { id: 'web', name: 'Веброзробка', createdAt }
const geo = { id: 'geo', name: 'Географія', createdAt }

export const categories = [
  { ...web, quizzes: [{ id: 'react', title: 'Основи React' }] },
  { ...geo, quizzes: [{ id: 'europe', title: 'Столиці Європи' }] },
]

const quiz = {
  id: 'react',
  title: 'Основи React',
  description: 'Перевірка знань',
  createdAt,
  updatedAt: null,
  settings: {
    timeLimitSeconds: null,
    shuffleQuestions: null,
    showCorrectAnswers: true,
  },
  categories: [web],
}

export const quizzes: QuizListItem[] = [
  { ...quiz, questionCount: 2 },
  {
    ...quiz,
    id: 'europe',
    title: 'Столиці Європи',
    categories: [geo],
    questionCount: 1,
  },
]

export const details: QuizDetails = {
  ...quiz,
  questions: [
    {
      id: 'q1',
      text: 'Який хук зберігає стан?',
      answers: ['useState', 'useEffect', 'useId', 'useMemo'].map((text, i) => ({
        id: 'a' + i,
        text,
        isCorrect: i === 0,
      })),
    },
    {
      id: 'q2',
      text: 'Який атрибут потрібен у списку?',
      answers: ['role', 'key', 'type', 'name'].map((text, i) => ({
        id: 'b' + i,
        text,
        isCorrect: i === 1,
      })),
    },
  ],
}

export const server = setupServer(
  http.get('*/categories', () => HttpResponse.json(categories)),
  http.get('*/quizzes', () => HttpResponse.json(quizzes)),
  http.get('*/quizzes/react', () => HttpResponse.json(details)),
)
