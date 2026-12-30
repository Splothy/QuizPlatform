import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useAccount } from '../account/useAccount'
import Dialog from '../../shared/components/Dialog'
import Icon from '../../shared/components/Icon'
import Pagination from '../../shared/components/Pagination'
import RequestError from '../../shared/components/RequestError'
import { Upload } from './MediaPicker'
import { ImageThumb, LibraryHeader, Storage } from './LibraryCommon'
import { bytes, deadline } from './format'
import {
  mediaQuery,
  useUploading,
  clean,
  libraryError,
  useRefreshLibrary,
  type Asset,
} from './libraryApi'

type Action =
  { kind: 'upload' | 'clean' } | { kind: 'view' | 'delete'; asset: Asset }
export default function MediaPage() {
  const { user } = useAccount()
  const [page, setPage] = useState(1)
  const [action, setAction] = useState<Action>()
  const [message, setMessage] = useState('')
  const query = useQuery(mediaQuery(user.id, page))
  const uploading = useUploading()
  const refresh = useRefreshLibrary()
  const deletion = useMutation({
    mutationFn: clean,
    onSuccess: async (count) => {
      await refresh()
      setMessage(
        count
          ? 'Видалено зображень — ' + count + '.'
          : 'Невикористаних зображень немає.',
      )
      setAction(undefined)
      if (page > 1) setPage(1)
    },
  })
  function open(action: Action) {
    deletion.reset()
    setMessage('')
    setAction(action)
  }
  return (
    <>
      <LibraryHeader folder="media">
        <button
          className="button primary"
          onClick={() => open({ kind: 'upload' })}
        >
          <Icon name="plus" />
          Додати зображення
        </button>
      </LibraryHeader>
      {query.isPending ? (
        <p role="status">Завантаження медіатеки…</p>
      ) : query.isError ? (
        <RequestError
          error={query.error}
          onRetry={() => void query.refetch()}
        />
      ) : (
        <>
          <Storage {...query.data} />
          <div className="shelf-heading">
            <p>
              Вибирай зображення під час редагування квізів. Невикористані файли
              видаляються через 24 години.
            </p>
            {query.data.total > 0 && (
              <button
                className="auth-text"
                onClick={() => open({ kind: 'clean' })}
              >
                Звільнити місце
              </button>
            )}
          </div>
          {message && (
            <p className="shelf-note" role="status">
              {message}
            </p>
          )}
          {!query.data.items.length && (
            <p className="shelf-note">Зображень поки немає.</p>
          )}
          <ul className="asset-grid">
            {query.data.items.map((asset, i) => (
              <li key={asset.id}>
                <button
                  className="asset-open"
                  onClick={() => open({ kind: 'view', asset })}
                >
                  <ImageThumb
                    id={asset.id}
                    alt={'Відкрити зображення ' + ((page - 1) * 12 + i + 1)}
                  />
                </button>
                <div className="asset-caption">
                  <strong>{bytes(asset.sizeBytes)}</strong>
                  {asset.unusedSince ? (
                    <button
                      className="icon-button erase"
                      aria-label={
                        'Видалити зображення ' + ((page - 1) * 12 + i + 1)
                      }
                      onClick={() => open({ kind: 'delete', asset })}
                    >
                      <Icon name="trash" />
                    </button>
                  ) : (
                    <Icon name="check" />
                  )}
                </div>
                <p>
                  {asset.unusedSince
                    ? 'Видалення після ' + deadline(asset.unusedSince)
                    : 'Використовується'}
                </p>
              </li>
            ))}
          </ul>
          <Pagination
            page={page}
            pages={Math.ceil(query.data.total / query.data.pageSize)}
            onChange={setPage}
            label="Сторінки медіатеки"
          />
        </>
      )}
      {action && (
        <Dialog
          title={
            action.kind === 'upload'
              ? 'Додати зображення'
              : action.kind === 'view'
                ? 'Перегляд зображення'
                : action.kind === 'delete'
                  ? 'Видалити зображення?'
                  : 'Звільнити місце?'
          }
          onDismiss={() => {
            if (!deletion.isPending && !uploading) setAction(undefined)
          }}
        >
          <div className="dialog-form shelf-dialog">
            {'asset' in action && (
              <ImageThumb id={action.asset.id} alt="Вибране зображення" />
            )}
            {action.kind === 'upload' ? (
              <Upload
                onUploaded={() => {
                  setAction(undefined)
                  setPage(1)
                  setMessage(
                    'Зображення є в медіатеці. Однакові файли займають місце лише раз.',
                  )
                }}
              />
            ) : action.kind === 'view' ? (
              <>
                <p>
                  {bytes(action.asset.sizeBytes)} ·{' '}
                  {new Date(action.asset.createdAt).toLocaleString('uk-UA')}
                </p>
                <p>
                  Щоб використати це зображення, у «Моїх квізах» відкрий
                  «Редагувати» й вибери обкладинку або зображення запитання чи
                  відповіді.
                </p>
                {action.asset.unusedSince && (
                  <button
                    className="button secondary"
                    onClick={() =>
                      open({ kind: 'delete', asset: action.asset })
                    }
                  >
                    Видалити
                  </button>
                )}
              </>
            ) : (
              <>
                <p>
                  {action.kind === 'delete'
                    ? 'Відновити цей файл буде неможливо.'
                    : 'Видаляться лише зображення без посилань у квізах, до 100 за раз. Відновити їх буде неможливо.'}
                </p>
                {deletion.error && (
                  <p role="alert">{libraryError(deletion.error)}</p>
                )}
                <button
                  className="button primary"
                  disabled={deletion.isPending}
                  onClick={() =>
                    deletion.mutate(
                      action.kind === 'delete' ? action.asset.id : undefined,
                    )
                  }
                >
                  {deletion.isPending
                    ? 'Видалення…'
                    : action.kind === 'delete'
                      ? 'Видалити файл'
                      : 'Видалити невикористані'}
                </button>
              </>
            )}
          </div>
        </Dialog>
      )}
    </>
  )
}
