import { useId, useLayoutEffect, useRef, type ReactNode } from 'react'
import Icon from './Icon'

type Props = { title: string; children: ReactNode; onDismiss: () => void }

export default function Dialog({ title, children, onDismiss }: Props) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  useLayoutEffect(() => {
    const dialog = ref.current
    if (!dialog) return
    dialog.showModal()
    return () => dialog.close()
  }, [])
  return (
    <dialog
      className="dialog"
      ref={ref}
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault()
        onDismiss()
      }}
    >
      <div className="dialog-heading">
        <h2 id={titleId}>{title}</h2>
        <button
          type="button"
          className="icon-button"
          aria-label="Закрити"
          onClick={onDismiss}
        >
          <Icon name="close" />
        </button>
      </div>
      {children}
    </dialog>
  )
}
