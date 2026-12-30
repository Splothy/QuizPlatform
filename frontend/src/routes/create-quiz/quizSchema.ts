import { z } from 'zod'
import { image } from '../library/libraryApi'
export const kinds = {
  single: 'Один варіант',
  multiple: 'Кілька варіантів',
  boolean: 'Правда чи неправда',
  text: 'Текстова відповідь',
  order: 'Порядок',
  matching: 'Відповідності',
  poll: 'Опитування',
}
export const penalties = {
  none: 'Без штрафу',
  proportional: 'Пропорційний',
  zero: 'Обнулити бали',
  custom: 'Власний відсоток',
}
export const kindSchema = z.enum([
  'single',
  'multiple',
  'boolean',
  'text',
  'order',
  'matching',
  'poll',
])
export const penaltySchema = z.enum(['none', 'proportional', 'zero', 'custom'])
const rules = z.object({
  points: z.int(),
  seconds: z.int(),
  partial: z.boolean(),
  penalty: penaltySchema,
  percent: z.number(),
  totalSeconds: z.int(),
  shuffleQuestions: z.boolean(),
  shuffleAnswers: z.boolean(),
  showAnswers: z.boolean(),
})
const option = z.object({
  id: z.guid(),
  text: z.string().nullable(),
  image: image.nullable(),
  correct: z.boolean(),
  match: z.string().nullable(),
})
const question = z.object({
  id: z.guid(),
  type: kindSchema,
  text: z.string().nullable(),
  image: image.nullable(),
  options: z.array(option).nullable(),
  accepted: z.array(z.string()).nullable(),
  caseSensitive: z.boolean(),
  points: z.int().nullable(),
  seconds: z.int().nullable(),
  partial: z.boolean().nullable(),
  penalty: penaltySchema.nullable(),
  percent: z.number().nullable(),
  anonymous: z.boolean(),
  singleChoice: z.boolean(),
})
export const quizSchema = z.object({
  title: z.string(),
  description: z.string(),
  categoryIds: z.array(z.string()),
  cover: image.nullable(),
  defaults: rules,
  questions: z.array(question),
})
export const draftSchema = z.object({
  id: z.guid(),
  revision: z.int(),
  publishedId: z.guid().nullable(),
  document: quizSchema,
})
export type Draft = z.infer<typeof draftSchema>
export type QuizDocument = Draft['document']
export type Rules = QuizDocument['defaults']
export type Question = QuizDocument['questions'][number]
export type Kind = Question['type']
export type Option = z.infer<typeof option>
export function newOption(text = ''): Option {
  return {
    id: crypto.randomUUID(),
    text,
    image: null,
    correct: false,
    match: null,
  }
}
export function newQuestion(type: Kind): Question {
  const labels =
    type === 'boolean'
      ? ['Правда', 'Неправда']
      : type === 'matching' || type === 'order'
        ? ['', '']
        : ['', '', '', '']
  return {
    id: crypto.randomUUID(),
    type,
    text: '',
    image: null,
    options: type === 'text' ? null : labels.map(newOption),
    accepted: type === 'text' ? [''] : null,
    caseSensitive: false,
    points: null,
    seconds: null,
    partial: null,
    penalty: null,
    percent: null,
    anonymous: false,
    singleChoice: false,
  }
}
export function startQuiz(): QuizDocument {
  return {
    title: '',
    description: '',
    cover: null,
    categoryIds: [],
    defaults: {
      points: 1000,
      seconds: 0,
      partial: false,
      penalty: 'none',
      percent: 0,
      totalSeconds: 0,
      shuffleQuestions: false,
      shuffleAnswers: false,
      showAnswers: true,
    },
    questions: [newQuestion('single')],
  }
}
export function move<T>(items: T[], from: number, to: number) {
  if (to < 0 || to >= items.length || from < 0 || from >= items.length)
    return items
  const next = items.slice()
  next.splice(to, 0, ...next.splice(from, 1))
  return next
}
