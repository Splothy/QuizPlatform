import type { QueryClient } from '@tanstack/react-query'
import {
  redirect,
  type LoaderFunctionArgs,
  type RouteObject,
} from 'react-router'
import QuizzesPage from '../routes/quizzes/QuizzesPage'
import NotFoundPage from '../shared/components/NotFoundPage'
import RouteError from '../shared/components/RouteError'
import RootLayout from './RootLayout'
import { requireUser, guestOnly } from './authMiddleware'
import PrivateLayout from './PrivateLayout'

// Старе посилання не містить ID серверної спроби.
function openCard({ params }: LoaderFunctionArgs) {
  return redirect('/quizzes/' + encodeURIComponent(params.quizId ?? ''))
}

export function createRoutes(client: QueryClient): RouteObject[] {
  return [
    {
      path: '/',
      Component: RootLayout,
      ErrorBoundary: RouteError,
      HydrateFallback: () => 'Завантаження…',
      children: [
        { index: true, Component: QuizzesPage },
        {
          path: 'privacy',
          lazy: {
            Component: async () =>
              (await import('../routes/policies/Policies')).Privacy,
          },
        },
        {
          path: 'cookies',
          lazy: {
            Component: async () =>
              (await import('../routes/policies/Policies')).Cookies,
          },
        },
        {
          path: 'terms',
          lazy: {
            Component: async () =>
              (await import('../routes/policies/Policies')).Terms,
          },
        },
        {
          path: 'attempts/:attemptId/result',
          lazy: {
            Component: async () =>
              (await import('../routes/statistics/ResultPage')).default,
          },
        },
        {
          path: 'attempts/:attemptId',
          lazy: {
            Component: async () =>
              (await import('../routes/attempt/AttemptPage')).default,
          },
        },
        {
          path: 'live/:runId',
          lazy: {
            Component: async () =>
              (await import('../routes/join/LivePage')).default,
          },
        },
        {
          path: 'join',
          lazy: {
            Component: async () =>
              (await import('../routes/join/JoinPage')).default,
          },
        },
        {
          path: 'quizzes/:quizId',
          lazy: {
            Component: async () =>
              (await import('../routes/quiz/QuizDetailsPage')).default,
          },
        },
        { path: 'quizzes/:quizId/play', loader: openCard },
        { path: 'quizzes/:quizId/result', loader: openCard },
        {
          path: 'auth/google',
          lazy: {
            Component: async () =>
              (await import('../routes/login/GooglePage')).default,
          },
        },
        {
          middleware: [guestOnly(client)],
          children: [
            {
              path: 'login',
              lazy: {
                Component: async () =>
                  (await import('../routes/login/LoginPage')).default,
              },
            },
            {
              path: 'invitation',
              lazy: {
                Component: async () =>
                  (await import('../routes/login/InvitationPage')).default,
              },
            },
            {
              path: 'register',
              lazy: {
                Component: async () =>
                  (await import('../routes/login/RegisterPage')).default,
              },
            },
            {
              path: 'forgot-password',
              lazy: {
                Component: async () =>
                  (await import('../routes/login/ForgotPage')).default,
              },
            },
            {
              path: 'restore',
              lazy: {
                Component: async () =>
                  (await import('../routes/login/RestorePage')).default,
              },
            },
          ],
        },
        {
          middleware: [requireUser(client, ['Admin', 'SuperAdmin'])],
          Component: PrivateLayout,
          children: [
            {
              path: 'admin',
              lazy: {
                Component: async () =>
                  (await import('../routes/admin/AdminPage')).default,
              },
              children: [
                {
                  index: true,
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/AdminPage')).Overview,
                  },
                },
                {
                  path: 'users',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Users')).default,
                  },
                },
                {
                  path: 'quizzes',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Content')).Quizzes,
                  },
                },
                {
                  path: 'games',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Content')).Games,
                  },
                },
                {
                  path: 'reports',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Content')).Reports,
                  },
                },
                {
                  path: 'categories',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Catalog')).Categories,
                  },
                },
                {
                  path: 'proposals',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Catalog')).Proposals,
                  },
                },
                {
                  path: 'avatars',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Catalog')).Avatars,
                  },
                },
                {
                  path: 'storage',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Metrics')).Storage,
                  },
                },
                {
                  path: 'analytics',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Analytics')).default,
                  },
                },
                {
                  path: 'audit',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Metrics')).Audit,
                  },
                },
                {
                  path: 'settings',
                  handle: 'super-only',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Settings')).default,
                  },
                },
                {
                  path: 'monitoring',
                  handle: 'super-only',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/admin/Monitoring')).default,
                  },
                },
              ],
            },
          ],
        },
        {
          middleware: [requireUser(client)],
          Component: PrivateLayout,
          children: [
            {
              path: 'account',
              lazy: {
                Component: async () =>
                  (await import('../routes/account/AccountLayout')).default,
              },
              children: [
                {
                  index: true,
                  lazy: {
                    Component: async () =>
                      (await import('../routes/account/ProfilePage')).default,
                  },
                },
                {
                  path: 'security',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/login/SecurityPage')).default,
                  },
                },
                {
                  path: 'preferences',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/account/PreferencesPage'))
                        .default,
                  },
                },
                {
                  path: 'quizzes',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/library/LibraryPage')).default,
                  },
                },
                {
                  path: 'media',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/library/MediaPage')).default,
                  },
                },
                {
                  path: 'trash',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/library/LibraryPage')).default,
                  },
                },
                {
                  path: 'history',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/account/AccountLists')).History,
                  },
                },
                {
                  path: 'notifications',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/account/AccountLists'))
                        .Notifications,
                  },
                },
              ],
            },
            {
              path: 'drafts/:quizId/edit',
              lazy: {
                Component: async () =>
                  (await import('../routes/create-quiz/CreateQuizPage'))
                    .default,
              },
            },
            {
              path: 'quizzes/new',
              lazy: {
                Component: async () =>
                  (await import('../routes/create-quiz/CreateQuizPage'))
                    .default,
              },
            },
            {
              path: 'drafts/:quizId',
              lazy: {
                Component: async () =>
                  (await import('../routes/quiz/QuizLayout')).default,
              },
              children: [
                {
                  path: 'play',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/play/PlayPage')).default,
                  },
                },
                {
                  path: 'result',
                  lazy: {
                    Component: async () =>
                      (await import('../routes/result/ResultPage')).default,
                  },
                },
              ],
            },
          ],
        },
        { path: '*', Component: NotFoundPage },
      ],
    },
  ]
}
