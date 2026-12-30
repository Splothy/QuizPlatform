import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { QuizListItem } from '../src/shared/types/quiz'

export const categories = [
  { id: 'web', name: 'Веброзробка' },
  { id: 'geo', name: 'Географія' },
]
export const account = {
  id: 'user',
  email: 'user@example.test',
  firstName: 'Олена',
  lastName: 'Коваль',
  profileType: 'Personal',
  googleLinked: false,
  hasPassword: true,
  nickname: 'Олена',
  role: 'User',
  twoFactorEnabled: false,
}
export const details = {
  id: 'react',
  title: 'Основи React',
  description: 'Перевірка знань',
  nickname: 'Олена',
  versionId: 'version',
  bookmarked: false,
  sourceTitle: null,
  sourceAuthor: null,
  sourceId: null,
  visibility: 'public',
  maxPoints: 2000,
  variant: 1,
  allowCopy: true,
  questionCount: 2,
  categoryIds: ['web'],
  coverId: null,
  durationSeconds: null,
}
export const quizzes: QuizListItem[] = [
  { ...details, popularity: 2 },
  {
    ...details,
    id: 'europe',
    title: 'Столиці Європи',
    categoryIds: ['geo'],
    questionCount: 1,
    popularity: 1,
  },
]
export const draft = {
  id: 'react',
  revision: 1,
  publishedId: null,
  document: {
    title: details.title,
    description: details.description,
    categoryIds: ['web'],
    defaults: { seconds: 0, shuffleQuestions: false, showAnswers: true },
    questions: [
      {
        id: 'q1',
        type: 'single',
        text: 'Який хук зберігає стан?',
        options: ['useState', 'useEffect', 'useId', 'useMemo'].map(
          (text, i) => ({ id: 'a' + i, text, correct: i === 0 }),
        ),
      },
      {
        id: 'q2',
        type: 'single',
        text: 'Який атрибут потрібен у списку?',
        options: ['role', 'key', 'type', 'name'].map((text, i) => ({
          id: 'b' + i,
          text,
          correct: i === 1,
        })),
      },
    ],
  },
}
export function page(items: QuizListItem[]) {
  return { items, total: items.length, pageNumber: 1, pageSize: 25 }
}
export const server = setupServer(
  http.get('*/api/notifications/unread-count', () =>
    HttpResponse.json({ count: 0 }),
  ),
  http.get('*/api/auth/session', () => HttpResponse.json(account)),
  http.get('*/api/auth/csrf', () => HttpResponse.json({ token: 'test-token' })),
  http.get('*/api/categories', () => HttpResponse.json(categories)),
  http.get('*/api/quizzes', ({ request }) => {
    const params = new URL(request.url).searchParams
    const term = params.get('search')?.toLowerCase() ?? ''
    const ids = params.getAll('categoryId')
    return HttpResponse.json(
      page(
        quizzes.filter(
          (q) =>
            q.title.toLowerCase().includes(term) &&
            (!ids.length || q.categoryIds.some((id) => ids.includes(id))),
        ),
      ),
    )
  }),
  http.get('*/api/quizzes/mine', () =>
    HttpResponse.json({
      ...page([]),
      usage: {
        active: 0,
        trashed: 0,
        quizLimit: 5,
        questionLimit: 50,
        usedBytes: 0,
        limitBytes: 10240,
      },
    }),
  ),
  http.get('*/api/quizzes/react', () => HttpResponse.json(details)),
  http.get('*/api/quizzes/:id/rules', () =>
    HttpResponse.json({
      versionId: 'version',
      remaining: 1,
      active: null,
      votingClosed: false,
      questionCount: 2,
      durationSeconds: null,
      rules: {
        limit: 2,
        free: false,
        game: false,
        showBoard: true,
        reveal: 'finish',
      },
    }),
  ),
  http.get('*/api/quizzes/:id/leaderboard', () => HttpResponse.json(page([]))),
  http.get('*/api/quizzes/react/draft', () => HttpResponse.json(draft)),
)
