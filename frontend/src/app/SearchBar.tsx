import { useEffect, useRef } from 'react'
import Icon from '../shared/components/Icon'

type Props = { value: string; onChange: (value: string) => void }

export default function SearchBar({ value, onChange }: Props) {
  const inputRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    function focusSearch(event: KeyboardEvent) {
      if (
        event.key === '/' &&
        !event.ctrlKey &&
        !event.altKey &&
        !event.metaKey &&
        event.target !== inputRef.current
      ) {
        event.preventDefault()
        inputRef.current?.focus()
      }
    }

    window.addEventListener('keydown', focusSearch)
    return () => window.removeEventListener('keydown', focusSearch)
  }, [])

  return (
    <form role="search" onSubmit={(event) => event.preventDefault()}>
      <label className="sr-only" htmlFor="quiz-search">
        Пошук квізів за назвою
      </label>
      <Icon name="search" />
      <input
        ref={inputRef}
        id="quiz-search"
        type="search"
        placeholder="Пошук квізів..."
        value={value}
        onChange={(event) => onChange(event.target.value)}
      />
      {value ? (
        <button
          type="button"
          aria-label="Очистити пошук"
          onClick={() => {
            onChange('')
            inputRef.current?.focus()
          }}
        >
          <Icon name="close" />
        </button>
      ) : (
        <kbd aria-hidden="true">/</kbd>
      )}
    </form>
  )
}
