import { z } from 'zod'

const categorySchema = z.object({ id: z.string(), name: z.string() })
export const categoriesSchema = z.array(categorySchema)
export type Category = z.infer<typeof categorySchema>

const cardSchema = z.object({
  id: z.string(),
  title: z.string(),
  description: z.string(),
  nickname: z.string(),
  categoryIds: z.array(z.string()),
  coverId: z.string().nullable(),
  questionCount: z.int().nonnegative(),
  durationSeconds: z.int().nonnegative().nullable(),
  allowCopy: z.boolean(),
  bookmarked: z.boolean(),
})

export const quizListSchema = z.object({
  items: z.array(cardSchema.extend({ popularity: z.int().nonnegative() })),
  total: z.int().nonnegative(),
  pageNumber: z.int().positive(),
  pageSize: z.int().positive(),
})
export const quizCardSchema = cardSchema.extend({
  versionId: z.string(),
  visibility: z.enum(['private', 'unlisted', 'public']),
  maxPoints: z.int().nonnegative(),
  variant: z.int().positive(),
  sourceId: z.string().nullable(),
  sourceTitle: z.string().nullable(),
  sourceAuthor: z.string().nullable(),
})

export type QuizPage = z.infer<typeof quizListSchema>
export type QuizListItem = QuizPage['items'][number]
export type QuizCardData = z.infer<typeof quizCardSchema>
