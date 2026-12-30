import { bytes } from './format'
import { NavLink } from 'react-router'
import type { ReactNode } from 'react'
import { pageTitle } from '../../shared/brand'
import Icon from '../../shared/components/Icon'
import type { Folder } from './libraryApi'
import './library.css'

const labels = { quizzes: 'Мої квізи', media: 'Медіатека', trash: 'Кошик' }
export function LibraryHeader({
  folder,
  children,
}: {
  folder: Folder
  children?: ReactNode
}) {
  return (
    <>
      <title>{pageTitle(labels[folder])}</title>
      <div className="shelf-heading">
        <h1>{labels[folder]}</h1>
        {children}
      </div>
      <nav className="shelf-tabs" aria-label="Бібліотека">
        <NavLink to="/account/quizzes">
          <Icon name="cards" />
          Квізи
        </NavLink>
        <NavLink to="/account/media">
          <Icon name="image" />
          Медіатека
        </NavLink>
        <NavLink to="/account/trash">
          <Icon name="trash" />
          Кошик
        </NavLink>
      </nav>
    </>
  )
}
export function Storage({
  usedBytes,
  limitBytes,
}: {
  usedBytes: number
  limitBytes: number
}) {
  const ratio = limitBytes ? usedBytes / limitBytes : 1
  return (
    <div className="quota">
      <div>
        Сховище{' '}
        <strong>
          {bytes(usedBytes)} з {bytes(limitBytes)}
        </strong>
      </div>
      <meter
        aria-label="Використане місце"
        min="0"
        value={Math.min(1, ratio)}
        max="1"
      />
      {ratio >= 0.8 && (
        <p role="status">
          {ratio >= 1 ? 'Ліміт сховища вичерпано.' : 'Місце закінчується.'}{' '}
          Видали невикористані зображення в медіатеці.
        </p>
      )}
    </div>
  )
}
export function ImageThumb({ id, alt }: { id: string; alt: string }) {
  return (
    <img
      className="asset-image"
      src={'/api/media/' + id}
      alt={alt}
      loading="lazy"
      decoding="async"
    />
  )
}
