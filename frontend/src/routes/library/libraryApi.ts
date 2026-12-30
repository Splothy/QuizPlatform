import {
  queryOptions,
  useQueryClient,
  useIsMutating,
} from '@tanstack/react-query'
import { z } from 'zod'
import { get, post, request, HttpError } from '../../shared/api/httpClient'
import { useAccount } from '../account/useAccount'

const storage = {
  usedBytes: z.int().nonnegative(),
  limitBytes: z.int().nonnegative(),
}
const usage = z.object({
  ...storage,
  active: z.int(),
  trashed: z.int(),
  quizLimit: z.int(),
  questionLimit: z.int(),
})
const visibility = z.enum(['private', 'unlisted', 'public'])
const quiz = z.object({
  id: z.guid(),
  title: z.string(),
  revision: z.int(),
  publishedId: z.guid().nullable(),
  visibility,
  allowCopy: z.boolean(),
  isBlocked: z.boolean(),
  isHidden: z.boolean(),
  reviewRequestedAt: z.string().nullable(),
  hasUnpublishedChanges: z.boolean(),
  questionCount: z.int(),
  deletedAt: z.string().nullable(),
  coverId: z.guid().nullable(),
  sourceTitle: z.string().nullable(),
  sourceAuthor: z.string().nullable(),
  sourceId: z.guid().nullable(),
})
const page = { total: z.int(), pageNumber: z.int(), pageSize: z.int() }
const library = z.object({ ...page, usage, items: z.array(quiz) })
const asset = z.object({
  id: z.guid(),
  sizeBytes: z.int(),
  unusedSince: z.string().nullable(),
  createdAt: z.string(),
})
const media = z.object({ ...page, ...storage, items: z.array(asset) })
export const image = z.object({ assetId: z.guid(), alt: z.string().nullable() })
const option = z.looseObject({
  id: z.guid(),
  text: z.string().nullable(),
  image: image.nullable(),
})
const prompt = z.looseObject({
  id: z.guid(),
  type: z.string(),
  text: z.string().nullable(),
  image: image.nullable(),
  options: z.array(option).nullable(),
})
const preview = z.object({
  revision: z.int(),
  errors: z.record(z.string(), z.array(z.string())),
  total: z.int(),
  ready: z.int(),
  totalSeconds: z.int(),
  skipped: z.array(z.int()),
  maxPoints: z.number(),
  questions: z.array(
    prompt.extend({
      number: z.int(),
      singleChoice: z.boolean(),
      anonymous: z.boolean(),
      seconds: z.int(),
      points: z.int(),
      matches: z.array(z.string()).nullable(),
    }),
  ),
})
const versions = z.array(
  z.object({
    id: z.guid(),
    variant: z.int(),
    publishedAt: z.string(),
    questionCount: z.int(),
    maxPoints: z.number(),
    durationSeconds: z.int().nullable(),
  }),
)
export type Quiz = z.infer<typeof quiz>
export type Usage = z.infer<typeof usage>
export type Asset = z.infer<typeof asset>
export type ImageUse = z.infer<typeof image>
export type PreviewData = z.infer<typeof preview>
export type Visibility = z.infer<typeof visibility>
export type Folder = 'quizzes' | 'media' | 'trash'
export type TrashAction = 'trash' | 'restore' | 'permanent'
export const quizPath = (id: string) => '/quizzes/' + id

export function read<T>(
  user: string,
  path: string,
  schema: z.ZodType<T>,
  kind: 'list' | 'detail' = 'detail',
) {
  return queryOptions({
    queryKey: ['quizzes', 'mine', user, kind, path],
    queryFn: async ({ signal }) => schema.parse(await get(path, signal)),
    gcTime: 0,
    staleTime: 0,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  })
}
export function mineQuery(
  user: string,
  trash: boolean,
  page: number,
  search = '',
  quizId?: string,
) {
  const params = new URLSearchParams({
    deleted: String(trash),
    page: String(page),
    pageSize: '10',
  })
  if (search) params.set('search', search)
  if (quizId) params.set('quizId', quizId)
  return {
    ...read(user, '/quizzes/mine?' + params, library, 'list'),
    refetchOnWindowFocus: true,
  }
}
export const mediaQuery = (user: string, page: number) =>
  read(user, '/media?pageSize=12&page=' + page, media, 'list')
export const previewQuery = (user: string, id: string, questionId?: string) =>
  read(
    user,
    quizPath(id) +
      '/preview' +
      (questionId ? '?questionId=' + encodeURIComponent(questionId) : ''),
    preview,
  )
export const versionsQuery = (user: string, id: string) =>
  read(user, quizPath(id) + '/versions', versions)
export function publish(
  q: Pick<Quiz, 'id' | 'revision'>,
  visibility: Visibility,
  allowCopy: boolean,
  confirmPublic: boolean,
) {
  return post(quizPath(q.id) + '/publish', {
    revision: q.revision,
    visibility,
    allowCopy: visibility !== 'private' && allowCopy,
    confirmPublic,
  })
}
export function moveQuiz(id: string, action: TrashAction) {
  const path = quizPath(id)
  return action === 'restore'
    ? post(path + '/restore')
    : request(path + (action === 'permanent' ? '/permanent' : ''), {
        method: 'DELETE',
      })
}
export const uploadKey = ['library', 'upload'] as const
export function useUploading() {
  return useIsMutating({ mutationKey: uploadKey }) > 0
}
export async function upload(file: File, lossless: boolean) {
  const data = new FormData()
  data.append('file', file)
  return z
    .object({ id: z.guid() })
    .parse(await post('/media?lossless=' + lossless, data)).id
}
export async function clean(id?: string) {
  if (id) {
    await request('/media/' + id, { method: 'DELETE' })
    return 1
  }
  return z.object({ deleted: z.int() }).parse(await post('/media/cleanup'))
    .deleted
}

export function useRefreshLibrary() {
  const client = useQueryClient()
  const { user } = useAccount()
  return async (id?: string) => {
    await Promise.all([
      client.invalidateQueries({
        queryKey: ['quizzes', 'mine', user.id, 'list'],
      }),
      ...(id
        ? [
            ['quizzes', 'catalog'],
            ['quizzes', 'card', user.id, id],
            ['publication', id],
            ['drafts', id],
            ['attempts/mine', user.id],
          ].map((queryKey) => client.invalidateQueries({ queryKey }))
        : []),
    ])
  }
}
const messages: Record<string, string> = {
  'Question quota exceeded.':
    'Досягнуто ліміту запитань. Прибери зайві й збережи ще раз.',
  'Category no longer exists.':
    'Категорія вже недоступна. Онови список і вибери іншу.',
  'Blocked quiz requires review.':
    'Публікація буде доступна після перевірки квізу.',
  'Withdraw the review before editing.':
    'Під час перевірки квіз не можна редагувати.',
  'Draft changed. Refresh the preview.':
    'Чернетка змінилася. Відкрий перегляд знову.',
  'Draft changed. Reload before saving.':
    'Чернетку змінено в іншій вкладці. Відкрий її знову перед збереженням.',
  'Save the latest draft first.':
    'Квіз змінився. Онови бібліотеку й перевір чернетку.',
  'Storage quota exceeded.':
    'Недостатньо місця. Звільни сховище або вибери менший файл.',
  'Platform storage budget reached.': 'Сховище платформи заповнене.',
  'File is still in use.': 'Зображення вже використовується у квізі.',
  'This quiz still has dependent activity.':
    'Є активні проходження. Остаточне видалення доступне після їх завершення.',
  'Host already has a game.': 'У тебе вже є активна гра або лобі.',
  'Live game limit reached.': 'Усі кімнати зайняті. Спробуй пізніше.',
  'Quiz quota reached, including trash.':
    'Досягнуто ліміту квізів разом із кошиком.',
}
export function libraryError(error: Error) {
  if (!(error instanceof HttpError))
    return 'Не вдалося виконати дію. Перевір з’єднання й онови сторінку.'
  const issues = Object.entries(error.problem.errors ?? {}).map(
    ([key, values]) => {
      const index = /^questions\[(\d+)\]/.exec(key)?.[1]
      return (
        (index ? 'Запитання ' + (Number(index) + 1) + '. ' : '') +
        values.join(' ')
      )
    },
  )
  return (
    messages[error.problem.title ?? ''] ?? (issues.join(' ') || error.message)
  )
}
