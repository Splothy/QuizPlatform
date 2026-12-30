import { test, expect } from 'vitest'
import { reconcile } from '../src/routes/attempt/answerQueue'
import type { Question } from '../src/routes/attempt/attemptApi'
const pending = {
  epoch: 1,
  expires: 0,
  questionId: 'q',
  requestId: 'edit',
  revision: 1,
  answer: { text: 'Другий' },
  confirm: false,
  previous: 'first',
}
const current: Question = {
  id: 'q',
  revision: 1,
  confirmed: false,
  answered: false,
  options: [],
  matches: [],
  points: 1,
  type: 'text',
  anonymous: false,
  singleChoice: false,
}

test('відновлення повторює саме невідправлений запит, зокрема після передачі вкладки', () => {
  expect(reconcile(pending, current, 2)).toEqual({ ...pending, epoch: 2 })
  expect(
    reconcile(pending, { ...current, revision: 2, requestId: 'first' }, 2),
  ).toMatchObject({ requestId: 'edit', revision: 2, epoch: 2 })
})
test('підтверджену, застарілу або чужу редакцію черга не надсилає', () => {
  for (const changed of [
    { id: 'other' },
    { confirmed: true },
    { requestId: 'edit' },
    { revision: 2, requestId: 'unknown' },
  ])
    expect(reconcile(pending, { ...current, ...changed }, 1)).toBeUndefined()
  expect(reconcile(pending, current, 0)).toBeUndefined()
})
