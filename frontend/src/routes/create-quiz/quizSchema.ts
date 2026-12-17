import { z } from 'zod'
import type { CreateQuizRequest } from '../../shared/types/quiz'

const chooseAnswer = 'Позначте правильну відповідь.'

export const quizSchema = z.object({
  title: z
    .string()
    .trim()
    .min(3, 'Введіть щонайменше 3 символи.')
    .max(255, 'Максимум 255 символів.'),
  description: z
    .string()
    .trim()
    .min(3, 'Введіть щонайменше 3 символи.')
    .max(500, 'Максимум 500 символів.'),
  categoryIds: z.array(z.string()).min(1, 'Оберіть хоча б одну категорію.'),
  timeLimit: z
    .string()
    .refine(
      (value) =>
        value === '' ||
        (/^\d+$/.test(value) &&
          Number(value) > 0 &&
          Number(value) <= 2147483647),
      'Введіть додатне ціле число секунд або залиште поле порожнім.',
    ),
  shuffleQuestions: z.boolean(),
  showCorrectAnswers: z.boolean(),
  questions: z
    .array(
      z.object({
        text: z.string().trim().min(1, 'Введіть запитання.'),
        answers: z
          .array(z.string().trim().min(1, 'Введіть відповідь.'))
          .length(4),
        correct: z
          .string({ error: chooseAnswer })
          .regex(/^[0-3]$/, chooseAnswer),
      }),
    )
    .min(1),
})

export type QuizFormValues = z.infer<typeof quizSchema>

export function emptyQuestion() {
  return { text: '', answers: ['', '', '', ''], correct: '' }
}

export function toRequest(values: QuizFormValues): CreateQuizRequest {
  return {
    title: values.title,
    description: values.description,
    categoryIds: values.categoryIds,
    settings: {
      timeLimitSeconds:
        values.timeLimit === '' ? null : Number(values.timeLimit),
      shuffleQuestions: values.shuffleQuestions,
      showCorrectAnswers: values.showCorrectAnswers,
    },
    questions: values.questions.map((question) => ({
      text: question.text,
      answers: question.answers.map((text, index) => ({
        text,
        isCorrect: index === Number(question.correct),
      })),
    })),
  }
}
