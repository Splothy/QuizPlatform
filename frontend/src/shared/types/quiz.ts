import { z } from 'zod'

const categorySchema = z.object({
  id: z.string(),
  name: z.string(),
  createdAt: z.string(),
})

export const categoriesSchema = z.array(
  categorySchema.extend({
    quizzes: z.array(z.object({ id: z.string(), title: z.string() })),
  }),
)

const quizSchema = z.object({
  id: z.string(),
  title: z.string(),
  description: z.string(),
  createdAt: z.string(),
  updatedAt: z.string().nullable(),
  settings: z.object({
    timeLimitSeconds: z.int().positive().nullable(),
    shuffleQuestions: z.boolean().nullable(),
    showCorrectAnswers: z.boolean().nullable(),
  }),
})

export const createdQuizSchema = quizSchema.extend({
  categoryIds: z.array(z.string()),
})

const quizWithCategories = quizSchema.extend({
  categories: z.array(categorySchema),
})

export const quizListSchema = z.array(
  quizWithCategories.extend({ questionCount: z.int().nonnegative() }),
)

export const quizDetailsSchema = quizWithCategories.extend({
  questions: z.array(
    z.object({
      id: z.string(),
      text: z.string(),
      answers: z.array(
        z.object({
          id: z.string(),
          text: z.string(),
          isCorrect: z.boolean(),
        }),
      ),
    }),
  ),
})

export type Category = z.infer<typeof categorySchema>
export type QuizListItem = z.infer<typeof quizListSchema>[number]
export type QuizDetails = z.infer<typeof quizDetailsSchema>

export type CreateQuizRequest = {
  title: string
  description: string
  categoryIds: string[]
  settings: QuizDetails['settings']
  questions: {
    text: string
    answers: { text: string; isCorrect: boolean }[]
  }[]
}
