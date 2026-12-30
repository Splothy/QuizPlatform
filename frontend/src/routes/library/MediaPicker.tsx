import Dialog from '../../shared/components/Dialog'
import Icon from '../../shared/components/Icon'
import { useUploading } from './libraryApi'
import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useAccount } from '../account/useAccount'
import Pagination from '../../shared/components/Pagination'
import {
  mediaQuery,
  uploadKey,
  upload,
  libraryError,
  useRefreshLibrary,
  type ImageUse,
} from './libraryApi'
import { ImageThumb, Storage } from './LibraryCommon'
import { bytes } from './format'

export function Upload({ onUploaded }: { onUploaded: (id: string) => void }) {
  const refresh = useRefreshLibrary()
  const [file, setFile] = useState<File>()
  const [lossless, setLossless] = useState(true)
  const [version, setVersion] = useState(0)
  const mutation = useMutation({
    mutationKey: uploadKey,
    mutationFn: (file: File) => upload(file, lossless),
    gcTime: 0,
    onSuccess: async (id) => {
      setFile(undefined)
      setVersion((v) => v + 1)
      await refresh()
      onUploaded(id)
    },
  })
  const invalid =
    file &&
    (!file.size ||
      file.size > 8388608 ||
      !['image/webp', 'image/jpeg', 'image/png'].includes(file.type))
  return (
    <fieldset className="upload-box" disabled={mutation.isPending}>
      <label className="auth-field">
        Зображення PNG, JPEG або WebP до 8 МіБ
        <input
          key={version}
          type="file"
          accept="image/png,image/jpeg,image/webp"
          onChange={(e) => {
            setFile(e.target.files?.[0])
            mutation.reset()
          }}
        />
      </label>
      <label>
        <input
          type="checkbox"
          checked={!lossless}
          onChange={(e) => {
            setLossless(!e.target.checked)
            mutation.reset()
          }}
        />{' '}
        Дозволити зменшення розміру та якості
      </label>
      <p>
        {lossless
          ? 'Стиснення без втрат. Максимум 1600 пікселів на сторону та 500 КіБ після обробки.'
          : 'Завеликі зображення можуть втратити деталізацію.'}
      </p>
      {invalid && (
        <p role="alert">Вибери непорожній PNG, JPEG або WebP до 8 МіБ.</p>
      )}
      {mutation.error && <p role="alert">{libraryError(mutation.error)}</p>}
      <button
        type="button"
        className="button primary"
        disabled={!file || invalid}
        onClick={() => {
          if (file) mutation.mutate(file)
        }}
      >
        {mutation.isPending ? 'Завантаження…' : 'Завантажити'}
      </button>
    </fieldset>
  )
}
function Picker({ choose }: { choose: (id: string) => void }) {
  const { user } = useAccount()
  const [page, setPage] = useState(1)
  const query = useQuery(mediaQuery(user.id, page))
  return (
    <div className="dialog-form media-picker">
      {query.isPending ? (
        <p role="status">Завантаження…</p>
      ) : query.isError ? (
        <button type="button" onClick={() => query.refetch()}>
          Повторити завантаження медіатеки
        </button>
      ) : (
        <>
          <Storage {...query.data} />
          <div className="asset-grid">
            {query.data.items.map((a, i) => (
              <button type="button" key={a.id} onClick={() => choose(a.id)}>
                <ImageThumb
                  id={a.id}
                  alt={'Вибрати зображення ' + ((page - 1) * 12 + i + 1)}
                />
                {bytes(a.sizeBytes)}
              </button>
            ))}
          </div>
          <Pagination
            page={page}
            pages={Math.ceil(query.data.total / query.data.pageSize)}
            onChange={setPage}
            label="Вибір зображення"
          />
        </>
      )}
      <Upload onUploaded={choose} />
    </div>
  )
}
export default function MediaPicker({
  label,
  image,
  onChange,
}: {
  label: string
  image: ImageUse | null
  onChange: (image: ImageUse | null) => void
}) {
  const [open, setOpen] = useState(false)
  return (
    <div className="image-control">
      <div className="shelf-main">
        <button
          type="button"
          className="auth-text"
          aria-expanded={open}
          onClick={() => setOpen(!open)}
        >
          <Icon name="image" />
          {label}
        </button>
        {image && (
          <button
            type="button"
            className="erase"
            onClick={() => onChange(null)}
          >
            Прибрати
          </button>
        )}
      </div>
      {image && (
        <div className="preview-option">
          <ImageThumb id={image.assetId} alt={image.alt ?? ''} />
          <label className="auth-field">
            Альтернативний опис
            <input
              maxLength={250}
              value={image.alt ?? ''}
              onChange={(e) => onChange({ ...image, alt: e.target.value })}
            />
          </label>
        </div>
      )}
      {open && (
        <MediaDialog
          label={label}
          close={() => setOpen(false)}
          choose={(assetId) => {
            onChange({ assetId, alt: null })
            setOpen(false)
          }}
        />
      )}
    </div>
  )
}

function MediaDialog({
  label,
  close,
  choose,
}: {
  label: string
  close: () => void
  choose: (id: string) => void
}) {
  const uploading = useUploading()
  return (
    <Dialog
      title={label}
      onDismiss={() => {
        if (!uploading) close()
      }}
    >
      <Picker choose={choose} />
    </Dialog>
  )
}
