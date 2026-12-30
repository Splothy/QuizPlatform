import { queryOptions } from '@tanstack/react-query'
import { z } from 'zod'
import { get } from '../../shared/api/httpClient'

// Старі посилання на тренування з одиночним вибором.
const singleChoiceDocument = z.object({
  title: z.string(),
  description: z.string(),
  categoryIds: z.array(z.string()),
  defaults: z.object({
    seconds: z.int().nonnegative(),
    shuffleQuestions: z.boolean(),
    showAnswers: z.boolean(),
  }),
  questions: z.array(
    z.object({
      id: z.string(),
      type: z.literal('single'),
      text: z.string(),
      options: z.array(
        z.object({ id: z.string(), text: z.string(), correct: z.boolean() }),
      ),
    }),
  ),
})

const draftSchema = z.object({
  id: z.string(),
  revision: z.int().nonnegative(),
  publishedId: z.string().nullable(),
  document: singleChoiceDocument,
})

// Поля з ключами відповідей доступні тільки в авторському перегляді.
function draftPreview({ id, document }: z.infer<typeof draftSchema>) {
  const { defaults, questions, title } = document
  return {
    id,
    title,
    settings: {
      timeLimitSeconds: defaults.seconds || null,
      shuffleQuestions: defaults.shuffleQuestions,
      showCorrectAnswers: defaults.showAnswers,
    },
    questions: questions.map(({ id, text, options }) => ({
      id,
      text,
      answers: options.map(({ id, text, correct }) => ({
        id,
        text,
        isCorrect: correct,
      })),
    })),
  }
}

export type QuizDetails = ReturnType<typeof draftPreview>

export function previewQuery(quizId: string) {
  return queryOptions({
    queryKey: ['drafts', quizId, 'preview'],
    queryFn: async ({ signal }) =>
      draftPreview(
        draftSchema.parse(
          await get(
            '/quizzes/' + encodeURIComponent(quizId) + '/draft',
            signal,
          ),
        ),
      ),
    gcTime: 0,
    staleTime: 0,
    refetchOnWindowFocus: false,
  })
}
