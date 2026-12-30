import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { z } from 'zod'
import { categoriesQuery } from '../../shared/api/quizzesApi'
import { Action, Data, List } from './Shared'
import { date, field } from './adminApi'

const category = z.object({ id: z.guid(), name: z.string(), quizzes: z.int() })
const proposal = z.object({
  id: z.guid(),
  name: z.string(),
  status: z.enum(['Pending', 'Approved', 'Rejected', 'Merged']),
  createdAt: z.string(),
  reviewedAt: z.string().nullable(),
  reason: z.string().nullable(),
})
const statuses = {
  '': 'Усі стани',
  Pending: 'Очікує',
  Approved: 'Схвалено',
  Rejected: 'Відхилено',
  Merged: 'Об’єднано',
}
const avatar = z.object({
  id: z.guid(),
  name: z.string(),
  kind: z.enum(['character', 'clothing']),
  assetKey: z.string(),
  enabled: z.boolean(),
})
const kinds = { '': 'Усі типи', character: 'Персонаж', clothing: 'Одяг' }
type Edit<T> = { item?: T; remove?: boolean }

function Target({ exclude }: { exclude?: string }) {
  const query = useQuery({ ...categoriesQuery, staleTime: 0 })
  return (
    <label>
      Цільова категорія
      <select name="categoryId" required defaultValue="">
        <option value="">Оберіть категорію</option>
        {query.data
          ?.filter((c) => c.id !== exclude)
          .map((c) => (
            <option value={c.id} key={c.id}>
              {c.name}
            </option>
          ))}
      </select>
      <Data query={query}>
        {(items) =>
          items.some((c) => c.id !== exclude)
            ? null
            : 'Спершу створіть іншу категорію.'
        }
      </Data>
    </label>
  )
}
export function Categories() {
  const [edit, setEdit] = useState<Edit<z.infer<typeof category>>>()
  const item = edit?.item
  return (
    <>
      <List
        path="categories"
        schema={category}
        search="Назва категорії"
        filters={{
          used: { '': 'Усі категорії', true: 'Використані', false: 'Вільні' },
        }}
        actions={
          <button className="button primary" onClick={() => setEdit({})}>
            Додати категорію
          </button>
        }
      >
        {(c) => (
          <>
            <div>
              <h3>{c.name}</h3>
              <small>Квізів · {c.quizzes}</small>
            </div>
            <div className="adm-buttons">
              <button onClick={() => setEdit({ item: c })}>Редагувати</button>
              <button onClick={() => setEdit({ item: c, remove: true })}>
                Видалити
              </button>
            </div>
          </>
        )}
      </List>
      {edit && (
        <Action
          title={
            edit.remove
              ? 'Видалити категорію?'
              : item
                ? 'Редагувати категорію'
                : 'Нова категорія'
          }
          close={() => setEdit(undefined)}
          submit={edit.remove ? 'Видалити' : 'Зберегти'}
          build={(form) => {
            const path = '/category-writes' + (item ? '/' + item.id : '')
            if (edit.remove)
              return {
                method: 'DELETE',
                path:
                  path +
                  (form.has('categoryId')
                    ? '?replacementId=' + field(form, 'categoryId')
                    : ''),
              }
            return {
              path,
              method: item ? 'PUT' : 'POST',
              data: { name: field(form, 'name') },
            }
          }}
        >
          {edit.remove && item ? (
            <>
              <strong>{item.name}</strong>
              {item.quizzes > 0 && (
                <>
                  <p>Виберіть, куди перенести квізи ({item.quizzes}).</p>
                  <Target exclude={item.id} />
                </>
              )}
            </>
          ) : (
            <label>
              Назва
              <input
                required
                maxLength={255}
                name="name"
                defaultValue={item?.name}
              />
            </label>
          )}
        </Action>
      )}
    </>
  )
}
function Review({
  item,
  close,
}: {
  item: z.infer<typeof proposal>
  close: () => void
}) {
  const [decision, setDecision] = useState('')
  return (
    <Action
      title={item.name}
      close={close}
      submit="Підтвердити рішення"
      build={(form) => ({
        path: '/admin/category-proposals/' + item.id + '/review',
        data: {
          decision,
          reason: field(form, 'reason') || undefined,
          categoryId: field(form, 'categoryId') || undefined,
        },
      })}
    >
      <label>
        Рішення
        <select
          value={decision}
          onChange={(e) => setDecision(e.target.value)}
          required
        >
          <option value="">Оберіть дію</option>
          <option value="approve">Створити категорію</option>
          <option value="merge">Об’єднати з наявною</option>
          <option value="reject">Відхилити</option>
        </select>
      </label>
      {decision === 'merge' && <Target />}
      <label>
        Коментар (необов’язково)
        <textarea name="reason" maxLength={1000} />
      </label>
    </Action>
  )
}
export function Proposals() {
  const [item, setItem] = useState<z.infer<typeof proposal>>()
  return (
    <>
      <List
        path="category-proposals"
        schema={proposal}
        search="Назва пропозиції"
        filters={{ status: statuses }}
      >
        {(p) => (
          <>
            <div>
              <h3>
                {p.name} <span>{statuses[p.status]}</span>
              </h3>
              <small>{date(p.reviewedAt ?? p.createdAt)}</small>
              {p.reason && <p>{p.reason}</p>}
            </div>
            {p.status === 'Pending' && (
              <button className="button secondary" onClick={() => setItem(p)}>
                Розглянути
              </button>
            )}
          </>
        )}
      </List>
      {item && <Review item={item} close={() => setItem(undefined)} />}
    </>
  )
}
export function Avatars() {
  const [edit, setEdit] = useState<Edit<z.infer<typeof avatar>>>()
  const item = edit?.item
  return (
    <>
      <List
        path="avatars"
        schema={avatar}
        search="Назва аватара"
        filters={{ kind: kinds }}
        actions={
          <button className="button primary" onClick={() => setEdit({})}>
            Додати аватар
          </button>
        }
      >
        {(a) => (
          <>
            <div>
              <h3>
                {a.name} <span>{a.enabled ? 'Активний' : 'Вимкнено'}</span>
              </h3>
              <small>
                {kinds[a.kind]} · {a.assetKey}
              </small>
            </div>
            <div className="adm-buttons">
              <button onClick={() => setEdit({ item: a })}>Редагувати</button>
              <button onClick={() => setEdit({ item: a, remove: true })}>
                Видалити
              </button>
            </div>
          </>
        )}
      </List>
      {edit && (
        <Action
          title={
            edit.remove
              ? 'Видалити аватар?'
              : item
                ? 'Редагувати аватар'
                : 'Новий аватар'
          }
          close={() => setEdit(undefined)}
          submit={edit.remove ? 'Видалити' : 'Зберегти'}
          build={(form) => {
            const path = '/admin/avatars' + (item ? '/' + item.id : '')
            if (edit.remove) return { path, method: 'DELETE' }
            return {
              path,
              method: item ? 'PUT' : 'POST',
              data: {
                name: field(form, 'name'),
                kind: field(form, 'kind'),
                assetKey: field(form, 'assetKey'),
                enabled: form.has('enabled'),
              },
            }
          }}
        >
          {edit.remove ? (
            <strong>{item?.name}</strong>
          ) : (
            <>
              <label>
                Назва
                <input
                  name="name"
                  defaultValue={item?.name}
                  required
                  maxLength={100}
                />
              </label>
              <label>
                Тип
                <select name="kind" defaultValue={item?.kind}>
                  <option value="character">Персонаж</option>
                  <option value="clothing">Одяг</option>
                </select>
              </label>
              <label>
                Ключ ресурсу
                <input
                  name="assetKey"
                  defaultValue={item?.assetKey}
                  required
                  maxLength={80}
                  pattern="[a-z0-9_\\-]+"
                  placeholder="player або cap"
                />
              </label>
              <p>
                Вкажіть ключ наявного зображення. Дозволені малі латинські
                літери, цифри, дефіс і підкреслення.
              </p>
              <label>
                <input
                  type="checkbox"
                  name="enabled"
                  defaultChecked={item?.enabled ?? true}
                />{' '}
                Доступний гравцям
              </label>
            </>
          )}
        </Action>
      )}
    </>
  )
}
