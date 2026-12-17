import type { RouteObject } from 'react-router'
import QuizzesPage from '../routes/quizzes/QuizzesPage'
import QuizDetailsPage from '../routes/quiz/QuizDetailsPage'
import QuizLayout from '../routes/quiz/QuizLayout'
import PlayPage from '../routes/play/PlayPage'
import ResultPage from '../routes/result/ResultPage'
import NotFoundPage from '../shared/components/NotFoundPage'
import RootLayout from './RootLayout'

export function createRoutes(): RouteObject[] {
  return [
    {
      path: '/',
      Component: RootLayout,
      children: [
        { index: true, Component: QuizzesPage },
        {
          path: 'quizzes/new',
          lazy: {
            Component: async () =>
              (await import('../routes/create-quiz/CreateQuizPage')).default,
          },
          HydrateFallback: () => 'Завантаження форми…',
        },
        {
          path: 'quizzes/:quizId',
          Component: QuizLayout,
          children: [
            { index: true, Component: QuizDetailsPage },
            { path: 'play', Component: PlayPage },
            { path: 'result', Component: ResultPage },
          ],
        },
        { path: '*', Component: NotFoundPage },
      ],
    },
  ]
}
