import { useEffect, useState, type RefObject } from 'react'
import { useLocation, useNavigate } from 'react-router'
import Icon from '../shared/components/Icon'

type Props = {
  term: string
  query: string
  inputRef: RefObject<HTMLInputElement | null>
}

export default function SearchBar({ term, query, inputRef }: Props) {
  const { key } = useLocation()
  const navigate = useNavigate()
  const [input, setInput] = useState({ key, value: term })
  const value =
    input.key === key || input.value.trim() === term ? input.value : term

  function onChange(value: string) {
    setInput({ key, value })
  }

  useEffect(() => {
    const text = value.trim()
    if (text === term) return
    const timer = setTimeout(() => {
      const params = new URLSearchParams(query)
      params.delete('page')
      if (text) params.set('search', text)
      else params.delete('search')
      void navigate(
        { pathname: '/', search: params.toString(), hash: '#catalog' },
        { replace: true, preventScrollReset: true },
      )
    }, 250)
    return () => clearTimeout(timer)
  }, [value, term, query, navigate])

  useEffect(() => {
    function focusSearch(event: KeyboardEvent) {
      if (
        event.key === '/' &&
        !event.ctrlKey &&
        !event.altKey &&
        !event.metaKey &&
        !(
          event.target instanceof Element &&
          event.target.closest(
            'dialog, input, select, textarea, [contenteditable]',
          )
        ) &&
        !document.querySelector('dialog[open]')
      ) {
        event.preventDefault()
        inputRef.current?.focus()
      }
    }

    window.addEventListener('keydown', focusSearch)
    return () => window.removeEventListener('keydown', focusSearch)
  }, [inputRef])

  return (
    <form
      className="catalog-search"
      role="search"
      onSubmit={(event) => event.preventDefault()}
    >
      <label className="sr-only" htmlFor="quiz-search">
        Пошук квізів за назвою, описом, автором або категорією
      </label>
      <Icon name="search" />
      <input
        ref={inputRef}
        id="quiz-search"
        type="search"
        maxLength={255}
        placeholder="Знайти квіз…"
        autoComplete="off"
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
